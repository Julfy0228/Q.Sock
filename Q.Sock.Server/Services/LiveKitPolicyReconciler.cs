using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Services;

/// <summary>Continuously applies Q.Sock access decisions to connected SFU participants.</summary>
public sealed class LiveKitPolicyReconciler(
    IServiceScopeFactory scopes,
    CallPresence presence,
    ILogger<LiveKitPolicyReconciler> log) : BackgroundService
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
                log.LogWarning(exception, "Не удалось обновить права участников медиасервера.");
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
        var now = DateTime.UtcNow;
        foreach (var room in await media.ListRooms(token))
        {
            if (!media.TryRoomId(room.Name, out var callId))
                continue;

            var call = await db.Calls.AsNoTracking().SingleOrDefaultAsync(row => row.Id == callId, token);
            if (call is null || call.Status != "live")
            {
                await media.DeleteRoom(room.Name, token);
                continue;
            }

            foreach (var participant in await media.ListParticipants(room.Name, token))
            {
                if (!LiveKitService.TryIdentity(participant.Identity, out var userId, out var sessionId))
                {
                    await media.Remove(room.Name, participant.Identity, token);
                    continue;
                }

                var member = await db.CallParticipants.AsNoTracking().SingleOrDefaultAsync(
                    row => row.CallId == callId && row.UserId == userId, token);
                var access = await db.ChatParticipants.AsNoTracking().SingleOrDefaultAsync(
                    row => row.ChatId == call.ChatId && row.UserId == userId, token);
                var active = member is { Removed: false } && access is { Active: true, CanConnect: true }
                    && (presence.Peers.Values.Any(peer => peer.CallId == callId && peer.UserId == userId
                        && peer.SessionId == sessionId)
                        || presence.MediaReconnectUntil.TryGetValue((callId, sessionId), out var reconnectUntil)
                        && reconnectUntil > now)
                    && await db.Users.AnyAsync(row => row.Id == userId && !row.IsSuspended, token)
                    && await db.DeviceSessions.AnyAsync(row => row.Id == sessionId && row.UserId == userId
                        && row.RevokedAtUtc == null && row.ExpiresAtUtc > now, token);
                if (!active)
                {
                    await media.Remove(room.Name, participant.Identity, token);
                    continue;
                }

                var muted = member!.Muted || !access!.CanSpeak;
                var canShare = member.CanShare && access!.CanShare;
                if (!LiveKitService.HasPermissions(participant.Permission, muted, false, canShare))
                    await media.Update(room.Name, participant.Identity, muted, false, canShare, token);
            }
        }
    }
}
