using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/calls")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminCallsController(ChatDbContext db, AccessService access, CallService calls,
    CallPresence presence, LiveKitService media) : ControllerBase
{
    [HttpGet]
    public async Task<object> List(string status = "live", int offset = 0, int limit = 50)
    {
        await access.Admin(User.UserId());
        if (status is not ("live" or "ended" or "all") || offset < 0 || limit is < 1 or > 100)
            throw new ApiException(400, "Некорректный фильтр или страница.");
        var query = db.Calls.AsNoTracking().Where(c => status == "all" || c.Status == status);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(c => c.CreatedAtUtc).ThenBy(c => c.Id)
            .Skip(offset).Take(limit)
            .Select(c => new
            {
                c.Id, c.ChatId, c.Status, c.CreatedAtUtc, c.LastJoinIssuedAtUtc,
                ChatType = db.Chats.Where(chat => chat.Id == c.ChatId).Select(chat => chat.Type).FirstOrDefault()
            }).ToArrayAsync();
        var snapshot = presence.Rooms;
        return new { total, mediaConfigured = media.Configured, items = rows.Select(c => new
        {
            c.Id, c.ChatId, c.Status, c.CreatedAtUtc, c.LastJoinIssuedAtUtc, c.ChatType,
            ConnectedCount = c.Status == "live" ? (snapshot.GetValueOrDefault(c.Id)?.Length ?? 0) : 0
        }) };
    }

    [HttpPost("{id:guid}/end")]
    public async Task<IActionResult> End(Guid id)
    {
        await calls.AdminEnd(id, User.UserId());
        return NoContent();
    }
}
