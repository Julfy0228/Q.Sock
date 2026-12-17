using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/invites")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminInvitesController(ChatDbContext db, AccessService access) : ControllerBase
{
    private Guid Me => User.UserId();

    public sealed record CreateInvite(string? Label, int MaxUses, int ValidHours);
    public sealed record InviteRow(Guid Id, string Label, Guid CreatedBy, DateTime CreatedAtUtc,
        DateTime ExpiresAtUtc, DateTime? RevokedAtUtc, int MaxUses, int UsedCount, string? CreatorLogin);

    [HttpGet]
    public async Task<object> List(int offset = 0, int limit = 50)
    {
        await access.Admin(Me);
        if (offset < 0 || limit is < 1 or > 100)
            throw new ApiException(400, "Некорректная страница.");
        var query = db.RegistrationInvites.AsNoTracking();
        var total = await query.CountAsync();
        var items = await query.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
            .Skip(offset).Take(limit)
            .Select(x => new InviteRow(x.Id,x.Label,x.CreatedBy,x.CreatedAtUtc,x.ExpiresAtUtc,
                x.RevokedAtUtc,x.MaxUses,x.UsedCount,
                db.Users.Where(user => user.Id == x.CreatedBy).Select(user => user.UserName).FirstOrDefault())).ToArrayAsync();
        return new { total, items };
    }

    [HttpGet("{id:guid}/users")]
    public async Task<object> Users(Guid id, int offset = 0, int limit = 50)
    {
        await access.Admin(Me);
        if (offset < 0 || limit is < 1 or > 100) throw new ApiException(400, "Некорректная страница.");
        var invite = await db.RegistrationInvites.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id)
            ?? throw new ApiException(404, "Приглашение не найдено.");
        var users = db.Users.AsNoTracking().Where(user => user.RegistrationInviteId == id);
        var total = await users.CountAsync();
        var items = await users.OrderBy(user => user.RegisteredAtUtc).ThenBy(user => user.Id).Skip(offset).Take(limit)
            .Select(user => new { user.UserName, user.DisplayName, user.RegisteredAtUtc }).ToArrayAsync();
        return new { total, items, untracked = Math.Max(0, invite.UsedCount - total) };
    }

    [HttpPost]
    public async Task<object> Create(CreateInvite request)
    {
        await access.Admin(Me);
        var label = request.Label?.Trim() ?? "";
        if (label.Length > 100 || request.MaxUses is < 1 or > 10000
            || request.ValidHours is < 1 or > 8760)
            throw new ApiException(400, "Название до 100 символов, от 1 до 10000 использований, срок от 1 до 8760 часов.");

        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireCurrentAdmin();
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var invite = new RegistrationInviteEntity
        {
            Id = Guid.NewGuid(), Label = label, CodeHash = Hash(code), CreatedBy = Me,
            CreatedAtUtc = now, ExpiresAtUtc = now.AddHours(request.ValidHours),
            MaxUses = request.MaxUses
        };
        db.RegistrationInvites.Add(invite);
        access.Audit(Me, "invite.create", invite.Id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        // The original secret is returned only at creation; it is never persisted.
        return new { invite = new InviteRow(invite.Id,invite.Label,invite.CreatedBy,
            invite.CreatedAtUtc,invite.ExpiresAtUtc,invite.RevokedAtUtc,invite.MaxUses,invite.UsedCount, null), code };
    }

    [HttpPost("{id:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid id)
    {
        await access.Admin(Me);
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireCurrentAdmin();
        var invite = await db.RegistrationInvites.SingleOrDefaultAsync(x => x.Id == id)
            ?? throw new ApiException(404, "Приглашение не найдено.");
        if (invite.RevokedAtUtc == null)
        {
            invite.RevokedAtUtc = DateTime.UtcNow;
            access.Audit(Me, "invite.revoke", id);
            await db.SaveChangesAsync();
        }
        await tx.CommitAsync();
        return NoContent();
    }

    internal static string Hash(string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code.Trim().ToLowerInvariant())));

    private async Task RequireCurrentAdmin()
    {
        if (!await db.Users.AnyAsync(x => x.Id == Me && x.Role == UserRole.Admin && !x.IsSuspended))
            throw new ApiException(403, "Только администратор сервера.");
    }
}
