using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin")]
public sealed class AdminUsersController(ChatDbContext db, AccessService access, IHubContext<ChatHub> hub) : ControllerBase
{
    private Guid Me => User.UserId();

    public sealed record UserRow(Guid Id, string? UserName, string DisplayName, UserRole Role,
        bool IsSuspended, DateTime? RegisteredAtUtc, Guid? AvatarVersion);
    public sealed record OnlineUserRow(Guid Id, string? UserName, string DisplayName);
    public sealed record OnlineUsersPage(OnlineUserRow[] Items, int Total);
    public sealed record AccessChange([property: JsonRequired] UserRole Role, [property: JsonRequired] bool IsSuspended);

    [HttpGet("users")]
    public async Task<object> Users(string? search = null, int offset = 0, int limit = 50)
    {
        await access.Admin(Me);
        if (offset < 0 || limit is < 1 or > 100)
            throw new ApiException(400, "Некорректная страница.");
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            if (term.Length > 100) throw new ApiException(400, "Слишком длинный запрос.");
            var normalized = term.ToUpperInvariant();
            query = query.Where(user => user.NormalizedUserName != null && user.NormalizedUserName.Contains(normalized)
                || user.DisplayName.Contains(term));
        }
        var total = await query.CountAsync();
        var rows = await query.OrderBy(user => user.NormalizedUserName).ThenBy(user => user.Id)
            .Skip(offset).Take(limit).Select(user => new UserRow(user.Id, user.UserName, user.DisplayName,
                user.Role, user.IsSuspended, user.RegisteredAtUtc, user.AvatarVersion)).ToArrayAsync();
        return new { items = rows, total };
    }

    [HttpGet("users/online")]
    public async Task<OnlineUsersPage> OnlineUsers([FromServices] UserPresence presence, int offset = 0, int limit = 30)
    {
        await access.Admin(Me);
        if (offset < 0 || limit is < 1 or > 100)
            throw new ApiException(400, "Некорректная страница.");

        var online = presence.OnlineUsers();
        var query = db.Users.AsNoTracking().Where(user => online.Contains(user.Id) && !user.IsSuspended);
        var total = await query.CountAsync();
        var rows = await query.OrderBy(user => user.NormalizedUserName).ThenBy(user => user.Id)
            .Skip(offset).Take(limit).Select(user => new OnlineUserRow(user.Id, user.UserName, user.DisplayName))
            .ToArrayAsync();
        return new OnlineUsersPage(rows, total);
    }

    [HttpPut("users/{id:guid}/access")]
    public async Task<IActionResult> UpdateAccess(Guid id, AccessChange change)
    {
        await access.Admin(Me);
        if (!Enum.IsDefined(change.Role)) throw new ApiException(400, "Неизвестная роль.");
        Guid[] revoked = [];
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            if (!await db.Users.AnyAsync(user => user.Id == Me && user.Role == UserRole.Admin && !user.IsSuspended))
                throw new ApiException(403, "Только администратор сервера.");
            var user = await db.Users.FindAsync(id) ?? throw new ApiException(404, "Пользователь не найден.");
            if (user.Role == UserRole.Admin && !user.IsSuspended &&
                (change.Role != UserRole.Admin || change.IsSuspended) &&
                !await db.Users.AnyAsync(other => other.Id != id && other.Role == UserRole.Admin && !other.IsSuspended))
                throw new ApiException(409, "Нельзя лишить прав последнего активного администратора.");
            if (user.Role == change.Role && user.IsSuspended == change.IsSuspended)
                return NoContent();
            var revoke = change.IsSuspended || user.Role != change.Role;
            user.Role = change.Role;
            user.IsSuspended = change.IsSuspended;
            if (revoke)
                revoked = await Revoke(id);
            access.Audit(Me, "user.access.update", id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        if (revoked.Length > 0)
            await hub.Clients.Groups(revoked.Select(ChatHub.SessionGroup).ToArray()).SendAsync("SessionRevoked");
        return NoContent();
    }

    [HttpPost("users/{id:guid}/sessions/revoke")]
    public async Task<IActionResult> RevokeSessions(Guid id)
    {
        Guid[] revoked;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await access.Admin(Me);
            if (!await db.Users.AnyAsync(user => user.Id == id))
                throw new ApiException(404, "Пользователь не найден.");
            revoked = await Revoke(id);
            access.Audit(Me, "user.sessions.revoke", id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        if (revoked.Length > 0)
            await hub.Clients.Groups(revoked.Select(ChatHub.SessionGroup).ToArray()).SendAsync("SessionRevoked");
        return NoContent();
    }

    private async Task<Guid[]> Revoke(Guid id)
    {
        var sessions = db.DeviceSessions.Where(session => session.UserId == id && session.RevokedAtUtc == null);
        var ids = await sessions.Select(session => session.Id).ToArrayAsync();
        var now = DateTime.UtcNow;
        await sessions.ExecuteUpdateAsync(setters => setters.SetProperty(session => session.RevokedAtUtc, now));
        return ids;
    }
}
