using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed record Peer(string ConnectionId, Guid UserId, Guid CallId, Guid SessionId);

public sealed class CallPresence
{
    public ConcurrentDictionary<string, Peer> Peers { get; } = new();
    internal ConcurrentDictionary<Guid, ConcurrentDictionary<Guid, byte>> Invitations { get; } = new();
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public ConcurrentDictionary<string, (bool Muted, bool CanShare)> Policies { get; } = new();
    public ConcurrentDictionary<Guid, DateTime> ReconnectingUntil { get; } = new();
    internal ConcurrentDictionary<(Guid CallId, Guid SessionId), DateTime> MediaReconnectUntil { get; } = new();
}

public sealed class CallService(
    ChatDbContext db,
    AccessService access,
    MessengerService messenger,
    IHubContext<ChatHub> hub,
    CallPresence presence,
    LiveKitService media,
    AndroidPushService? androidPush = null
)
{
    public async Task<CallEntity> Get(Guid id, Guid user)
    {
        var c = await db.Calls.FindAsync(id) ?? throw new ApiException(404, "Звонок не найден.");
        await access.Chat(c.ChatId, user);
        return c;
    }

    public Task<CallInfo> Start(Guid user, CallRequest request) => Start(user, request, null);

    public Task<CallInfo> StartWithRoomInvitations(Guid user, Guid roomId, IReadOnlySet<Guid> recipients) =>
        Start(user, new CallRequest { ChatId = roomId, RingAll = false }, recipients);

    private async Task<CallInfo> Start(Guid user, CallRequest r, IReadOnlySet<Guid>? roomRecipients)
    {
        var p = await access.Chat(r.ChatId, user);
        if (!p.CanConnect)
            throw new ApiException(403, "Подключение ограничено.");
        var chat =
            await db.Chats.FindAsync(r.ChatId) ?? throw new ApiException(404, "Чат не найден.");
        if (chat.Type == "channel")
            throw new ApiException(400, "Звонки доступны в голосовых комнатах и чатах.");
        if (roomRecipients is not null)
        {
            if (chat.Type != "room")
                throw new ApiException(400, "Выберите голосовую комнату.");
            await access.ManageChat(chat.Id, user);
        }
        var c = await db.Calls.SingleOrDefaultAsync(x =>
            x.ChatId == r.ChatId && x.Status == "live"
        );
        if (c is not null && roomRecipients is not null)
            return Dto(c);

        var ring = await db.ChatParticipants.Where(x =>
                x.ChatId == r.ChatId && x.Active && x.CanConnect && x.UserId != user
                && db.Users.Any(u => u.Id == x.UserId && !u.IsSuspended))
            .Select(x => x.UserId).ToArrayAsync();
        if (roomRecipients is not null)
        {
            ring = ring.Where(roomRecipients.Contains).ToArray();
            if (ring.Length == 0)
                throw new ApiException(400, "В выбранной аудитории нет доступных участников.");
        }
        else if (chat.Type == "room")
            ring = [];
        else if (chat.Type != "direct")
            ring = ring.Where(x => !r.ExcludedUserIds.Contains(x) && (r.RingAll || r.RingUserIds.Contains(x))).ToArray();

        if (c == null)
        {
            if (chat.Managed && roomRecipients is null)
                await access.ManageChat(chat.Id, user);
            c = new()
            {
                Id = Guid.NewGuid(),
                ChatId = r.ChatId,
                OrganizerId = user,
                Title = chat.Name,
                CreatedAtUtc = DateTime.UtcNow,
            };
            db.Calls.Add(c);
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                c = await db.Calls.SingleAsync(x => x.ChatId == r.ChatId && x.Status == "live");
                if (roomRecipients is not null)
                    return Dto(c);
            }
        }
        if (ring.Length > 0 && androidPush?.ProjectId is not null)
        {
            var invitations = presence.Invitations.GetOrAdd(c.Id, _ => new());
            var joining = presence.Peers.Values.Where(peer => peer.CallId == c.Id).Select(peer => peer.UserId).ToHashSet();
            var invited = ring.Where(recipient => !joining.Contains(recipient) && invitations.TryAdd(recipient, 0)).ToArray();
            androidPush.QueueCall("incoming", c.ChatId, c.Id, invited);
        }
        await hub.Clients.Users(ring.Select(x => x.ToString())).SendAsync("IncomingCall", Dto(c));
        await messenger.NotifyChat(r.ChatId, "call", Dto(c));
        return Dto(c);
    }

    public async Task<object> Join(Guid callId, Guid user, string connectionId, Guid sessionId)
    {
        await presence.Gate.WaitAsync();
        try
        {
            return await JoinLocked(callId, user, connectionId, sessionId);
        }
        finally
        {
            presence.Gate.Release();
        }
    }

    private async Task<object> JoinLocked(Guid callId, Guid user, string connectionId, Guid sessionId)
    {
        var c = await Get(callId, user);
        var p = await access.Chat(c.ChatId, user);
        if (!p.CanConnect)
            throw new ApiException(403, "Подключение запрещено модератором.");
        if (c.Status == "ended")
            throw new ApiException(409, "Звонок завершён.");
        if (c.Status == "planned")
        {
            await access.ManageChat(c.ChatId, user);
            c.Status = "live";
        }
        var cp = await db.CallParticipants.FindAsync(callId, user);
        if (cp?.Removed == true)
            throw new ApiException(403, "Вы исключены из этого звонка.");
        if (cp == null)
        {
            cp = new()
            {
                CallId = callId,
                UserId = user,
                CanShare = p.CanShare,
            };
            db.CallParticipants.Add(cp);
        }
        await db.SaveChangesAsync();
        foreach (var previous in presence.Peers.Values.Where(peer =>
            peer.CallId == callId && peer.SessionId == sessionId && peer.ConnectionId != connectionId).ToArray())
            await LeaveLocked(previous.ConnectionId, allowReconnect: true);
        var peers = presence.Peers.Values
            .Where(peer => peer.CallId == callId && peer.ConnectionId != connectionId)
            .ToArray();

        var maxParticipants = media.Configured ? 30 : 12;
        if (peers.Length >= maxParticipants)
            throw new ApiException(409,
                $"В этой конфигурации поддерживается до {maxParticipants} подключений к звонку.");

        if (presence.Peers.TryGetValue(connectionId, out var old) && old.CallId != callId)
            await LeaveLocked(connectionId);
        presence.Peers[connectionId] = new(connectionId, user, callId, sessionId);
        presence.ReconnectingUntil.TryRemove(callId, out _);
        presence.MediaReconnectUntil.TryRemove((callId, sessionId), out _);
        var muted = cp.Muted || !p.CanSpeak;
        var canShare = cp.CanShare && p.CanShare;
        presence.Policies[connectionId] = (muted, canShare);
        await hub.Clients.Clients(peers.Select(peer => peer.ConnectionId))
            .SendAsync("PeerJoined", new { connectionId, userId = user, callId });
        if (presence.Invitations.TryGetValue(callId, out var invited) && invited.TryRemove(user, out _))
            androidPush?.QueueCall("dismiss", c.ChatId, callId, [user]);
        await hub.Clients.User(user.ToString()).SendAsync("IncomingCallAnswered", callId);
        await messenger.NotifyChat(c.ChatId, "call-presence");
        return new
        {
            peers = peers.Select(peer => new { peer.ConnectionId, peer.UserId, peer.CallId }).ToArray(),
            muted,
            canShare,
        };
    }

    public async Task Signal(Guid user, string sender, string target, string type, JsonElement data)
    {
        if (type is not ("description" or "candidate" or "media") || data.GetRawText().Length > 100000 ||
            (type == "media" && (data.ValueKind != JsonValueKind.Object ||
                !data.TryGetProperty("camera", out var camera) || camera.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
                !data.TryGetProperty("screen", out var screen) || screen.ValueKind is not (JsonValueKind.True or JsonValueKind.False))))
            throw new ApiException(400, "Некорректный сигнал.");
        if (
            !presence.Peers.TryGetValue(sender, out var a)
            || !presence.Peers.TryGetValue(target, out var b)
            || a.UserId != user
            || a.CallId != b.CallId
        )
            throw new ApiException(403, "Участники не находятся в одном звонке.");
        var c = await Get(a.CallId, user);
        var targetAccess = await access.Chat(c.ChatId, b.UserId);
        var actor = await access.Chat(c.ChatId, user);
        if (
            c.Status != "live"
            || !actor.CanConnect
            || !targetAccess.CanConnect
            || await db.CallParticipants.AnyAsync(x =>
                x.CallId == c.Id && (x.UserId == user || x.UserId == b.UserId) && x.Removed
            )
        )
            throw new ApiException(403, "Звонок недоступен.");
        await hub
            .Clients.Client(target)
            .SendAsync(
                "RtcSignal",
                new
                {
                    from = sender,
                    type,
                    data,
                    callId = a.CallId,
                    userId = user,
                }
            );
    }

    public async Task Leave(string connectionId, bool allowReconnect = false)
    {
        await presence.Gate.WaitAsync();
        try
        {
            await LeaveLocked(connectionId, allowReconnect);
        }
        finally
        {
            presence.Gate.Release();
        }
    }

    private async Task LeaveLocked(string connectionId, bool allowReconnect = false)
    {
        presence.Policies.TryRemove(connectionId, out _);
        if (!presence.Peers.TryRemove(connectionId, out var peer))
            return;
        if (allowReconnect)
            presence.MediaReconnectUntil[(peer.CallId, peer.SessionId)] = DateTime.UtcNow.AddSeconds(75);
        else
            presence.MediaReconnectUntil.TryRemove((peer.CallId, peer.SessionId), out _);
        var others = presence.Peers.Values.Where(x => x.CallId == peer.CallId)
            .Select(x => x.ConnectionId).ToArray();
        if (others.Length > 0)
        {
            await hub.Clients.Clients(others)
                .SendAsync("PeerLeft", new { connectionId, callId = peer.CallId });
            var chatId = await db.Calls.Where(call => call.Id == peer.CallId)
                .Select(call => (Guid?)call.ChatId).SingleOrDefaultAsync();
            if (chatId is { } chat)
                await messenger.NotifyChat(chat, "call-presence");
            return;
        }
        if (allowReconnect)
        {
            presence.ReconnectingUntil[peer.CallId] = DateTime.UtcNow.AddSeconds(75);
            var chatId = await db.Calls.Where(call => call.Id == peer.CallId).Select(call => call.ChatId).SingleOrDefaultAsync();
            if (chatId != Guid.Empty) await messenger.NotifyChat(chatId, "call-presence");
        }
        else await CloseEmptyCall(peer.CallId);
    }

    private async Task CloseEmptyCall(Guid callId)
    {
        var updated = await db.Calls.Where(call => call.Id == callId && call.Status == "live")
            .ExecuteUpdateAsync(setters => setters.SetProperty(call => call.Status, "ended"));
        if (updated != 0)
        {
            var chatId = await db.Calls.Where(call => call.Id == callId).Select(call => call.ChatId).SingleAsync();
            NotifyMissed(callId, chatId);
            await messenger.NotifyChat(chatId, "call");
        }
    }

    public async Task CloseStaleCalls()
    {
        await presence.Gate.WaitAsync();
        try
        {
            var now = DateTime.UtcNow;
            foreach (var entry in presence.MediaReconnectUntil)
                if (entry.Value <= now)
                    presence.MediaReconnectUntil.TryRemove(entry);
            var active = presence.Peers.Values.Select(peer => peer.CallId)
                .Concat(presence.ReconnectingUntil.Where(entry => entry.Value > now).Select(entry => entry.Key)).Distinct().ToArray();
            var cutoff = now.AddMinutes(-2);
            var stale = await db.Calls.Where(call => call.Status == "live" &&
                call.CreatedAtUtc < cutoff && !active.Contains(call.Id) &&
                (call.StartsAtUtc == null || call.StartsAtUtc < cutoff))
                .Select(call => call.Id).ToArrayAsync();
            foreach (var call in stale)
                await CloseEmptyCall(call);
            foreach (var entry in presence.ReconnectingUntil.Where(entry => entry.Value <= now).ToArray())
            {
                presence.ReconnectingUntil.TryRemove(entry.Key, out _);
                if (!active.Contains(entry.Key)) await CloseEmptyCall(entry.Key);
            }
        }
        finally
        {
            presence.Gate.Release();
        }
    }

    public async Task Moderate(Guid callId, Guid actor, Guid target, string action)
    {
        var c = await Get(callId, actor);
        if (await db.Chats.AnyAsync(chat => chat.Id == c.ChatId && chat.Type == "direct"))
            throw new ApiException(400, "В личном звонке нет модераторских ограничений.");
        await access.ManageChat(c.ChatId, actor);
        var cp =
            await db.CallParticipants.FindAsync(callId, target)
            ?? throw new ApiException(404, "Участник ещё не подключался.");
        var permission = await access.Chat(c.ChatId, target);
        if (
            action == "allow-mic" && !permission.CanSpeak
            || action == "allow-share" && !permission.CanShare
        )
            throw new ApiException(400, "Сначала снимите ограничение в настройках участника чата.");
        if (action == "mute")
            cp.Muted = true;
        else if (action == "allow-mic")
            cp.Muted = false;
        else if (action == "remove")
            cp.Removed = true;
        else if (action == "deny-share")
            cp.CanShare = false;
        else if (action == "allow-share")
            cp.CanShare = true;
        else
            throw new ApiException(400, "Неизвестное действие.");
        access.Audit(actor, "call." + action, $"{callId}/{target}");
        await db.SaveChangesAsync();
        await hub
            .Clients.User(target.ToString())
            .SendAsync("CallModerated", new { callId, action });
        if (action == "remove")
            foreach (
                var p in presence
                    .Peers.Values.Where(x => x.CallId == callId && x.UserId == target)
                    .ToArray()
            )
                await Leave(p.ConnectionId);
    }

    public async Task End(Guid callId, Guid user)
    {
        var c = await Get(callId, user);
        if (!await db.Chats.AnyAsync(chat => chat.Id == c.ChatId && chat.Type == "direct"))
            await access.ManageChat(c.ChatId, user);
        c.Status = "ended";
        await db.SaveChangesAsync();
        var peers = presence.Peers.Values.Where(x => x.CallId == callId).ToArray();
        await hub
            .Clients.Clients(peers.Select(x => x.ConnectionId))
            .SendAsync("CallEnded", new { callId });
        foreach (var p in peers)
            await Leave(p.ConnectionId);
        NotifyMissed(callId, c.ChatId);
        await messenger.NotifyChat(c.ChatId, "call");
    }

    private void NotifyMissed(Guid callId, Guid chatId)
    {
        if (presence.Invitations.TryRemove(callId, out var invited))
            androidPush?.QueueCall("missed", chatId, callId, invited.Keys.ToArray());
    }

    public static CallInfo Dto(CallEntity c) =>
        new()
        {
            Id = c.Id,
            ChatId = c.ChatId,
            OrganizerId = c.OrganizerId,
            Title = c.Title,
            Status = c.Status,
            StartsAtUtc = c.StartsAtUtc is { } start ? DateTime.SpecifyKind(start, DateTimeKind.Utc) : null,
            DurationMinutes = c.DurationMinutes,
            Reminder = c.Reminder,
            ContactEmail = c.ContactEmail,
            Materials = JsonSerializer.Deserialize<string[]>(c.MaterialsJson) ?? [],
        };
}
