using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/presence")]
public sealed class PresenceController(ChatDbContext db, UserPresence presence) : ControllerBase
{
    [HttpPost]
    public async Task<UserPresenceInfo[]> Read([FromBody] Guid[] ids)
    {
        if (ids.Length > 100) throw new ApiException(400, "Слишком много пользователей.");
        var me = User.UserId();
        var permitted = await db.Users.Where(user => ids.Contains(user.Id) && !user.IsSuspended &&
            (user.Id == me || db.ChatParticipants.Any(other => other.UserId == user.Id && other.Active &&
                db.ChatParticipants.Any(own => own.ChatId == other.ChatId && own.UserId == me && own.Active))))
            .Select(user => new
            {
                user.Id,
                LastSeen = db.DeviceSessions.Where(session => session.UserId == user.Id)
                    .Max(session => (DateTime?)session.LastActivityAtUtc),
            }).ToArrayAsync();
        var online = presence.OnlineUsers();
        return permitted.Select(user => new UserPresenceInfo
        {
            UserId = user.Id,
            IsOnline = online.Contains(user.Id),
            LastSeenUtc = user.LastSeen is { } time ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : null,
        }).ToArray();
    }
}
