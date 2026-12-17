using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api")]
public sealed partial class SpacesController(
    ChatDbContext db,
    AccessService access,
    MessengerService messenger,
    IEnumerable<ISpaceCreationPolicy>? creationPolicies = null
) : ControllerBase
{
    private Guid Me => User.UserId();

    [HttpGet("spaces")]
    public async Task<object> Spaces()
    {
        var user = await access.User(Me);
        var managedSpaces = access.SpaceManagers(Me);
        var membershipManagement = access.SpaceManagers(Me, includeModerators: false);
        return await db
            .Spaces.Join(
                db.SpaceMembers.Where(x => x.UserId == Me && x.Active),
                g => g.Id,
                m => m.SpaceId,
                (g, m) =>
                    new SpaceInfo
                    {
                        Id = g.Id,
                        OwnerId = g.OwnerId,
                        AvatarVersion = g.AvatarVersion,
                        Name = g.Name,
                        CanManage = user.Role == UserRole.Admin || managedSpaces.Contains(g.Id),
                        CanManageMembers = user.Role == UserRole.Admin || membershipManagement.Contains(g.Id),
                        CanManageAdministrativeRoles = user.Role == UserRole.Admin || g.OwnerId == Me,
                        CanDelete = user.Role == UserRole.Admin || g.OwnerId == Me,
                    }
            )
            .ToArrayAsync();
    }

    [HttpPost("spaces")]
    public async Task<object> Create(NamedRequest r)
    {
        await access.User(Me);
        foreach (var policy in creationPolicies ?? [])
            await policy.EnsureCanCreate(Me, ControllerContext.HttpContext?.RequestAborted ?? default);
        var g = new SpaceEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = Me,
            Name = MessengerController.ValidName(r.Name),
        };
        db.Spaces.Add(g);
        db.SpaceMembers.Add(
            new()
            {
                SpaceId = g.Id,
                UserId = Me,
                Role = "owner",
            }
        );
        var c = new ChatEntity
        {
            Id = Guid.NewGuid(),
            SpaceId = g.Id,
            OwnerId = Me,
            Name = "Общий",
            Type = "channel",
        };
        db.Chats.Add(c);
        db.ChatParticipants.Add(
            new()
            {
                ChatId = c.Id,
                UserId = Me,
                Role = "owner",
            }
        );
        await db.SaveChangesAsync();
        return new { id = g.Id };
    }

    [HttpPatch("spaces/{id:guid}")]
    public async Task<IActionResult> Rename(Guid id, NamedRequest r)
    {
        var g = await access.ManageSpace(id, Me);
        g.Name = MessengerController.ValidName(r.Name);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("spaces/{id:guid}/members")]
    public async Task<object> Members(Guid id)
    {
        if (!await db.SpaceMembers.AnyAsync(x => x.SpaceId == id && x.UserId == Me && x.Active))
            throw new ApiException(403, "Нет доступа.");
        await access.User(Me);
        var members = await db
            .SpaceMembers.Where(x => x.SpaceId == id && x.Active)
            .Join(
                db.Users,
                m => m.UserId,
                u => u.Id,
                (m, u) =>
                    new
                    {
                        userId = u.Id,
                        u.UserName,
                        u.DisplayName,
                        u.AvatarVersion,
                        m.Role,
                    }
            )
            .ToArrayAsync();
        var roles = (await SpaceRolesControllerData.Assigned(db, id)).ToLookup(row => row.UserId, row => row.Role);
        return members.Select(member => new
        {
            member.userId, member.UserName, member.DisplayName, member.AvatarVersion, member.Role,
            Roles = SpaceRolesControllerData.InPriorityOrder(roles[member.userId]).ToArray(),
        });
    }

    [HttpPut("spaces/{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> Add(Guid id, Guid userId, MemberUpdate r)
    {
        var g = await access.ManageSpace(id, Me);
        if (r.Role is not ("member" or "moderator"))
            throw new ApiException(400, "Некорректная роль.");
        await access.EnsureSpaceMemberManagement(g, Me, userId, grantsModerator: r.Role == "moderator");
        await access.User(userId);
        var m = await db.SpaceMembers.FindAsync(id, userId);
        if (m?.Role == "owner")
            throw new ApiException(403, "Владельца нельзя изменить.");
        if (m == null)
        {
            m = new() { SpaceId = id, UserId = userId };
            db.SpaceMembers.Add(m);
        }
        m.Active = true;
        m.Role = r.Role;
        var chats = await db.Chats.Where(x => x.SpaceId == id).ToArrayAsync();
        foreach (var c in chats)
        {
            var p = await db.ChatParticipants.FindAsync(c.Id, userId);
            if (p == null)
            {
                p = new() { ChatId = c.Id, UserId = userId };
                db.ChatParticipants.Add(p);
            }
            p.Active = true;
            p.Role = r.Role;
        }
        await db.SaveChangesAsync();
        foreach (var c in chats)
            await messenger.NotifyChat(c.Id, "members");
        return NoContent();
    }

    [HttpDelete("spaces/{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid userId)
    {
        if (userId == Me)
        {
            await access.User(Me);
            if (await db.Spaces.AnyAsync(space => space.Id == id && space.OwnerId == Me))
                throw new ApiException(403, "Владелец не может выйти из пространства.");
        }
        else
        {
            var space = await access.ManageSpace(id, Me);
            await access.EnsureSpaceMemberManagement(space, Me, userId);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var m = await db.SpaceMembers.FindAsync(id, userId);
        if (m is not { Active: true })
            return NoContent();

        m.Active = false;
        var ids = db.Chats.Where(x => x.SpaceId == id).Select(x => x.Id);
        await db
            .ChatParticipants.Where(x => ids.Contains(x.ChatId) && x.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Active, false));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await messenger.NotifySpaceMembershipChanged(id, userId);
        return NoContent();
    }

    [HttpDelete("spaces/{id:guid}")]
    public async Task<object> Delete(Guid id)
    {
        await access.User(Me);
        await using var tx = await db.Database.BeginTransactionAsync();
        var g = await db.Spaces.AsNoTracking().SingleOrDefaultAsync(space => space.Id == id)
            ?? throw new ApiException(404, "Пространство не найдено.");
        if (!await access.HasSpaceOwnerAuthority(g, Me))
            throw new ApiException(403, "Удаление доступно создателю и администратору сервера.");
        var members = await db.SpaceMembers.Where(member => member.SpaceId == id && member.Active)
            .Select(member => member.UserId).ToArrayAsync();
        await db.Chats.Where(chat => chat.SpaceId == id && chat.Type == "room").ExecuteDeleteAsync();
        await db.Spaces.Where(space => space.Id == id).ExecuteDeleteAsync();
        access.Audit(Me, "space.delete", id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceDeleted(id, members);
        return new { pending = false };
    }

    [HttpGet("admin/spaces")]
    public async Task<SpaceInfo[]> AdminSpaces()
    {
        await access.Admin(Me);
        return await db.Spaces.AsNoTracking().OrderBy(space => space.Name).ThenBy(space => space.Id)
            .Select(space => new SpaceInfo { Id = space.Id, Name = space.Name, CanDelete = true })
            .ToArrayAsync();
    }

    [HttpGet("admin/policy")]
    public async Task<ServerPolicy> Policy()
    {
        await access.Admin(Me);
        return await access.Policy();
    }

    [HttpPut("admin/policy")]
    public async Task<IActionResult> Policy(ServerPolicy p)
    {
        await access.Admin(Me);
        if (!Enum.IsDefined(p.RegistrationMode))
            throw new ApiException(400, "Неизвестный режим регистрации.");
        if (p.MaxUploadMb is < 1 or > 100)
            throw new ApiException(400, "Лимит файла: 1–100 МБ.");
        var row = await db.Settings.FindAsync("policy");
        if (row == null)
        {
            row = new() { Id = "policy" };
            db.Settings.Add(row);
        }
        row.Json = JsonSerializer.Serialize(p);
        access.Audit(Me, "policy.update", "server");
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpGet("admin/audit")]
    public async Task<object> Audit()
    {
        await access.Admin(Me);
        return await db
            .AuditLog.AsNoTracking()
            .OrderByDescending(x => x.Id)
            .Take(200)
            .ToArrayAsync();
    }

    [HttpPost("admin/backup")]
    public async Task<IActionResult> Backup()
    {
        await access.Admin(Me);
        var path = Path.Combine(Path.GetTempPath(), $"qsock-{Guid.NewGuid():N}.db");
        try
        {
            await db.Database.OpenConnectionAsync();
            try
            {
                var source = (Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection();
                var settings = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = path,
                    Pooling = false,
                };
                await using var target = new Microsoft.Data.Sqlite.SqliteConnection(
                    settings.ToString()
                );
                await target.OpenAsync();
                source.BackupDatabase(target);
                await using var standalone = target.CreateCommand();
                standalone.CommandText = "PRAGMA journal_mode=DELETE";
                await standalone.ExecuteNonQueryAsync();
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
            var bytes = await System.IO.File.ReadAllBytesAsync(path);
            return File(
                bytes,
                "application/octet-stream",
                $"qsock-{DateTime.UtcNow:yyyyMMdd-HHmm}.db"
            );
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }
}
