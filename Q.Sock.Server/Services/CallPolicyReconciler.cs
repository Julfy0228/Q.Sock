using Livekit.Server.Sdk.Dotnet;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Services;

public sealed class CallPolicyReconciler(
    IServiceScopeFactory scopes, CallPresence presence, ILogger<CallPolicyReconciler> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(token))
        {
            try
            {
                await Reconcile(token);
            }
            catch (Exception exception) when (!token.IsCancellationRequested)
            {
                log.LogWarning(exception, "Не удалось обновить состояние звонков.");
            }
        }
    }

    private async Task Reconcile(CancellationToken token)
    {
        await using var scope = scopes.CreateAsyncScope();
        var media = scope.ServiceProvider.GetRequiredService<LiveKitService>();
        if (!media.Configured)
            return;

        var db = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
        var calls = scope.ServiceProvider.GetRequiredService<CallService>();
        var messenger = scope.ServiceProvider.GetRequiredService<MessengerService>();
        var roomIds = new HashSet<Guid>();
        foreach (var room in await media.ListRooms(token))
            if (media.TryRoomId(room.Name, out var id))
                roomIds.Add(id);
        var now = DateTime.UtcNow;
        var cutoff = now.AddMinutes(-2);
        var callRows = await db.Calls.AsNoTracking().Where(call => roomIds.Contains(call.Id) || call.Status == "live")
            .ToArrayAsync(token);
        var snapshot = new Dictionary<Guid, Guid[]>();
        var mediaStates = new Dictionary<(Guid, Guid), CallMediaState>();

        foreach (var call in callRows)
        {
            var room = media.RoomName(call.Id);
            if (call.Status != "live")
            {
                if (roomIds.Contains(call.Id))
                    await media.DeleteRoom(room, token);
                continue;
            }

            var connected = roomIds.Contains(call.Id) ? await media.ListParticipants(room, token) : [];
            if (connected.Length == 0)
            {
                await calls.CloseEmptyCall(call.Id, call.ChatId, cutoff, token);
                continue;
            }

            var allowed = await (from member in db.CallParticipants.AsNoTracking()
                join chat in db.ChatParticipants.AsNoTracking() on member.UserId equals chat.UserId
                join session in db.DeviceSessions.AsNoTracking() on member.UserId equals session.UserId
                join user in db.Users.AsNoTracking() on member.UserId equals user.Id
                where member.CallId == call.Id && !member.Removed && chat.ChatId == call.ChatId
                    && chat.Active && chat.CanConnect && !user.IsSuspended
                    && session.RevokedAtUtc == null && session.ExpiresAtUtc > now
                select new
                {
                    SessionId = session.Id, member.UserId,
                    Muted = member.Muted || member.Deafened || !chat.CanSpeak, member.Deafened,
                    CanShare = member.CanShare && chat.CanShare,
                }).ToDictionaryAsync(row => row.SessionId, token);
            var active = new HashSet<Guid>();
            foreach (var participant in connected)
            {
                if (!LiveKitService.TryIdentity(participant.Identity, out var user, out var session)
                    || !allowed.TryGetValue(session, out var policy) || policy.UserId != user)
                {
                    await media.Remove(room, participant.Identity, token);
                    continue;
                }

                if (!LiveKitService.HasPermissions(participant.Permission, policy.Muted, policy.Deafened, policy.CanShare))
                    await media.Update(room, participant.Identity, policy.Muted, policy.Deafened, policy.CanShare, token);
                var state = new CallMediaState(
                    policy.Muted || !participant.Tracks.Any(track => track.Source == TrackSource.Microphone && !track.Muted),
                    policy.Deafened || participant.Attributes.TryGetValue("deaf", out var deaf) && deaf == "true",
                    policy.Muted,
                    policy.Deafened,
                    participant.Tracks.Any(track => track.Source == TrackSource.Camera && !track.Muted),
                    participant.Tracks.Any(track => track.Source == TrackSource.ScreenShare && !track.Muted));
                var key = (call.Id, user);
                mediaStates[key] = mediaStates.TryGetValue(key, out var existing) ? existing.Merge(state) : state;
                active.Add(user);
            }

            var users = active.Order().ToArray();
            if (users.Length > 0)
                snapshot[call.Id] = users;
        }

        foreach (var orphan in roomIds.Except(callRows.Select(call => call.Id)))
            await media.DeleteRoom(media.RoomName(orphan), token);
        var previous = presence.Rooms;
        var previousMedia = presence.Media;
        presence.Update(snapshot, mediaStates);
        foreach (var call in callRows)
        {
            var before = previous.GetValueOrDefault(call.Id) ?? [];
            var after = snapshot.GetValueOrDefault(call.Id) ?? [];
            if (before.SequenceEqual(after) && after.All(user =>
                previousMedia.GetValueOrDefault((call.Id, user)) == mediaStates.GetValueOrDefault((call.Id, user))))
                continue;
            foreach (var user in after.Except(before))
                await calls.ParticipantJoined(call.Id, user);
            await messenger.NotifyChat(call.ChatId, "call-presence");
        }
    }
}
