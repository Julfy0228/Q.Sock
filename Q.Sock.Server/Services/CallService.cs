using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed class CallPresence
{
    public IReadOnlyDictionary<Guid, Guid[]> Rooms => rooms;
    private volatile IReadOnlyDictionary<Guid, Guid[]> rooms = new Dictionary<Guid, Guid[]>();

    public IReadOnlyDictionary<(Guid CallId, Guid UserId), CallMediaState> Media => media;
    private volatile IReadOnlyDictionary<(Guid CallId, Guid UserId), CallMediaState> media =
        new Dictionary<(Guid, Guid), CallMediaState>();

    internal void Update(IReadOnlyDictionary<Guid, Guid[]> snapshot,
        IReadOnlyDictionary<(Guid, Guid), CallMediaState> states)
    {
        media = states;
        rooms = snapshot;
    }
}

public sealed record CallMediaState(
    bool Muted, bool Deafened, bool MicrophoneLocked, bool SoundLocked, bool Camera, bool Sharing)
{
    public CallMediaState Merge(CallMediaState other) =>
        new(Muted && other.Muted, Deafened && other.Deafened, MicrophoneLocked || other.MicrophoneLocked,
            SoundLocked || other.SoundLocked, Camera || other.Camera, Sharing || other.Sharing);
}

public sealed class CallService(
    ChatDbContext db,
    AccessService access,
    MessengerService messenger,
    IHubContext<ChatHub> hub,
    CallPresence presence,
    LiveKitService media
) : IPluginCalls
{
    public async Task<CallEntity> Get(Guid id, Guid user)
    {
        var c = await db.Calls.FindAsync(id) ?? throw new ApiException(404, "Звонок не найден.");
        await access.Chat(c.ChatId, user);
        return c;
    }

    public Task<CallInfo> Start(Guid user, CallRequest request) =>
        Start(user, request, null);

    public Task<CallInfo> StartWithRoomInvitations(Guid user, Guid roomId, IReadOnlySet<Guid> recipients) =>
        Start(user, new CallRequest { ChatId = roomId }, recipients);

    private async Task<CallInfo> Start(Guid user, CallRequest r, IReadOnlySet<Guid>? roomInvitations)
    {
        if (!media.Configured)
            throw new ApiException(503, "Медиасервер звонков не настроен.");
        var p = await access.Chat(r.ChatId, user);
        if (!p.CanConnect)
            throw new ApiException(403, "Подключение ограничено.");
        var chat =
            await db.Chats.FindAsync(r.ChatId) ?? throw new ApiException(404, "Чат не найден.");
        if (chat.Type == "channel")
            throw new ApiException(400, "Звонки доступны в голосовых комнатах и чатах.");
        if (roomInvitations is not null &&
            (chat.Type != "room" || !await access.CanModerateMessages(chat.Id, user)))
            throw new ApiException(403, "Недостаточно прав для вызова участников из голосовой комнаты.");
        var c = await db.Calls.SingleOrDefaultAsync(x =>
            x.ChatId == r.ChatId && x.Status == "live"
        );

        var ring = await db.ChatParticipants.Where(x =>
                x.ChatId == r.ChatId && x.Active && x.CanConnect && x.UserId != user
                && db.Users.Any(u => u.Id == x.UserId && !u.IsSuspended))
            .Select(x => x.UserId).ToArrayAsync();
        if (chat.Type == "room")
            ring = roomInvitations is null ? [] : ring.Where(roomInvitations.Contains).ToArray();
        else if (chat.Type != "direct")
            ring = ring.Where(x => !r.ExcludedUserIds.Contains(x) && (r.RingAll || r.RingUserIds.Contains(x))).ToArray();

        if (c == null)
        {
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
            }
        }
        await hub.Clients.Users(ring.Select(x => x.ToString())).SendAsync("IncomingCall", Dto(c));
        await messenger.NotifyChat(r.ChatId, "call", Dto(c));
        return Dto(c);
    }

    public async Task<CallJoinInfo> Join(Guid id, ClaimsPrincipal principal, CancellationToken token)
    {
        var user = principal.UserId();
        var session = Guid.Parse(principal.FindFirstValue("sid")!);
        var call = await Get(id, user);
        var permissions = await access.Chat(call.ChatId, user);
        if (!permissions.CanConnect)
            throw new ApiException(403, "Подключение ограничено.");
        if (call.Status != "live")
            throw new ApiException(409, "Звонок завершён.");

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var member = await db.CallParticipants.FindAsync([id, user], token);
        if (member?.Removed == true)
            throw new ApiException(403, "Вы исключены из этого звонка.");
        var deafened = member?.Deafened == true;
        var credentials = media.Join(id, user, session, deafened || member?.Muted == true || !permissions.CanSpeak,
            deafened, member?.CanShare != false && permissions.CanShare) with
        {
            CanModerateAudio = await access.CanModerateMessages(call.ChatId, user),
        };

        var now = DateTime.UtcNow;
        var updated = await db.Calls.Where(row => row.Id == id && row.Status == "live")
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.LastJoinIssuedAtUtc, now), token);
        if (updated == 0)
            throw new ApiException(409, "Звонок завершён.");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""INSERT INTO "CallParticipants" ("CallId", "UserId", "Removed", "Muted", "Deafened", "CanShare") VALUES ({id}, {user}, 0, 0, 0, 1) ON CONFLICT ("CallId", "UserId") DO NOTHING""",
            token);
        await transaction.CommitAsync(token);
        return credentials;
    }

    public async Task Leave(Guid id, ClaimsPrincipal principal, CancellationToken token)
    {
        var user = principal.UserId();
        var session = Guid.Parse(principal.FindFirstValue("sid")!);
        await Get(id, user);
        await media.Remove(media.RoomName(id), LiveKitService.Identity(user, session), token);
    }

    internal Task ParticipantJoined(Guid callId, Guid user) =>
        hub.Clients.User(user.ToString()).SendAsync("IncomingCallAnswered", callId);

    internal async Task CloseEmptyCall(Guid callId, Guid chatId, DateTime cutoff, CancellationToken token)
    {
        var updated = await db.Calls.Where(call => call.Id == callId && call.Status == "live"
                && call.CreatedAtUtc < cutoff && call.LastJoinIssuedAtUtc < cutoff)
            .ExecuteUpdateAsync(setters => setters.SetProperty(call => call.Status, "ended"), token);
        if (updated == 0)
            return;
        await messenger.NotifyChat(chatId, "call");
    }

    public async Task Moderate(Guid callId, Guid actor, Guid target, string action)
    {
        var c = await Get(callId, actor);
        if (c.Status != "live")
            throw new ApiException(409, "Звонок завершён.");
        var chat = await db.Chats.FindAsync(c.ChatId);
        if (chat?.Type == "direct")
            throw new ApiException(400, "В личном звонке нет модераторских ограничений.");
        if (actor == target || !await access.CanModerateMessages(c.ChatId, actor))
            throw new ApiException(403, "Недостаточно прав для этого действия.");
        var cp =
            await db.CallParticipants.FindAsync(callId, target)
            ?? throw new ApiException(404, "Участник ещё не подключался.");
        var permission = await access.Chat(c.ChatId, target);
        if (chat is not null)
            await access.EnsureSpaceChatTarget(chat, actor, target);
        if ((await access.User(actor)).Role != UserRole.Admin)
        {
            var spaceOwnerId = chat?.SpaceId is Guid spaceId
                ? (await db.Spaces.FindAsync(spaceId))?.OwnerId
                : null;
            if ((await access.User(target)).Role == UserRole.Admin || chat?.OwnerId == target || spaceOwnerId == target
                || chat?.OwnerId != actor && spaceOwnerId != actor &&
                await access.CanModerateMessages(c.ChatId, target))
                throw new ApiException(403, "У этого участника достаточно прав, чтобы отклонить ограничение.");
        }
        if (
            action == "allow-mic" && !permission.CanSpeak
            || action == "allow-share" && !permission.CanShare
        )
            throw new ApiException(400, "Сначала снимите ограничение в настройках участника чата.");
        if (action == "mute")
            cp.Muted = true;
        else if (action == "allow-mic")
            cp.Muted = false;
        else if (action == "deafen")
            cp.Deafened = true;
        else if (action == "allow-sound")
            cp.Deafened = false;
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

        var room = media.RoomName(callId);
        foreach (var participant in await media.ListParticipants(room, CancellationToken.None))
        {
            if (!LiveKitService.TryIdentity(participant.Identity, out var user, out _) || user != target)
                continue;
            if (cp.Removed)
                await media.Remove(room, participant.Identity, CancellationToken.None);
            else
                await media.Update(room, participant.Identity, cp.Muted || cp.Deafened || !permission.CanSpeak,
                    cp.Deafened, cp.CanShare && permission.CanShare, CancellationToken.None);
        }
        await messenger.NotifyChat(c.ChatId, "call-presence");
    }

    public async Task End(Guid callId, Guid user)
    {
        var c = await Get(callId, user);
        if (!await db.Chats.AnyAsync(chat => chat.Id == c.ChatId && chat.Type == "direct"))
            await access.ManageChat(c.ChatId, user);
        await Finish(c.Id, c.ChatId);
    }

    // Global administration is deliberately separate from membership-scoped call moderation.
    public async Task AdminEnd(Guid callId, Guid actor)
    {
        await access.Admin(actor);
        Guid chatId;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            if (!await db.Users.AnyAsync(u => u.Id == actor && u.Role == UserRole.Admin && !u.IsSuspended))
                throw new ApiException(403, "Только администратор сервера.");
            var call = await db.Calls.AsNoTracking().SingleOrDefaultAsync(c => c.Id == callId)
                ?? throw new ApiException(404, "Звонок не найден.");
            chatId = call.ChatId;
            var changed = await db.Calls.Where(c => c.Id == callId && c.Status == "live")
                .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "ended"));
            if (changed > 0)
            {
                access.Audit(actor, "call.admin.end", callId);
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }
        // Repeat requests can retry media cleanup even after the database state was committed.
        await NotifyEnded(callId, chatId);
    }

    private async Task Finish(Guid callId, Guid chatId)
    {
        await db.Calls.Where(c => c.Id == callId && c.Status == "live")
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, "ended"));
        await NotifyEnded(callId, chatId);
    }

    private async Task NotifyEnded(Guid callId, Guid chatId)
    {
        var users = presence.Rooms.GetValueOrDefault(callId) ?? [];
        await hub.Clients.Users(users.Select(id => id.ToString())).SendAsync("CallEnded", new { callId });
        await messenger.NotifyChat(chatId, "call");
        if (media.Configured)
            await media.DeleteRoom(media.RoomName(callId), CancellationToken.None);
    }

    public static CallInfo Dto(CallEntity c) =>
        new()
        {
            Id = c.Id,
            ChatId = c.ChatId,
            OrganizerId = c.OrganizerId,
            Title = c.Title,
            Status = c.Status,
        };
}
