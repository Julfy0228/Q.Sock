using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

public sealed partial class SpacesController
{
    [HttpGet("spaces/{id:guid}/roles")]
    public async Task<SpaceRoleInfo[]> Roles(Guid id)
    {
        await access.User(Me);
        if (!await db.SpaceMembers.AnyAsync(member => member.SpaceId == id && member.UserId == Me && member.Active))
            throw new ApiException(403, "Нет доступа к пространству.");
        return SpaceRolesControllerData.InPriorityOrder(
            (await db.SpaceRoles.Where(role => role.SpaceId == id).ToArrayAsync()).Select(SpaceRolesControllerData.Info)
        ).ToArray();
    }

    [HttpPost("spaces/{id:guid}/roles")]
    public async Task<SpaceRoleInfo> SaveRole(Guid id, SpaceRoleInfo request)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var space = await access.ManageSpace(id, Me);
        var name = request.Name.Trim();
        var color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim();
        if (name.Length is < 1 or > 64 || request.Position is < 1 or > 1000 ||
            (color is not null && (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))))
            throw new ApiException(400, "Проверьте название, цвет и приоритет роли (1–1000).");

        var role = request.Id == Guid.Empty
            ? new SpaceRoleEntity { SpaceId = id, Id = Guid.NewGuid() }
            : await db.SpaceRoles.FindAsync(id, request.Id)
                ?? throw new ApiException(404, "Роль не найдена.");
        if (request.MentionId is { } input)
        {
            var mentionId = input.Trim().ToLowerInvariant();
            if (mentionId.Length > 32 || mentionId == "all" || mentionId.StartsWith("role-", StringComparison.Ordinal) ||
                mentionId.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
                throw new ApiException(400, "ID упоминания может содержать латинские буквы, цифры, дефис или подчёркивание.");
            if (mentionId.Length != 0 && await db.SpaceRoles.AnyAsync(other =>
                    other.SpaceId == id && other.Id != role.Id && other.MentionId == mentionId))
                throw new ApiException(409, "Такое упоминание уже занято другой ролью.");
            role.MentionId = mentionId.Length == 0 ? null : mentionId;
        }
        if (role.CanAdminister || request.CanAdminister)
            await RequireAdministrativeRoleAccess(space);
        role.CanAdminister = request.CanAdminister;
        role.Name = name;
        role.Color = color;
        role.Position = request.Position;
        role.SeparateSection = request.SeparateSection;
        if (request.Id == Guid.Empty)
            db.SpaceRoles.Add(role);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return SpaceRolesControllerData.Info(role);
    }

    [HttpDelete("spaces/{id:guid}/roles/{roleId:guid}")]
    public async Task<IActionResult> DeleteRole(Guid id, Guid roleId)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        var space = await access.ManageSpace(id, Me);
        var role = await db.SpaceRoles.AsNoTracking().SingleOrDefaultAsync(role => role.SpaceId == id && role.Id == roleId);
        if (role?.CanAdminister == true)
            await RequireAdministrativeRoleAccess(space);
        var removed = await db.SpaceRoles.Where(role => role.SpaceId == id && role.Id == roleId).ExecuteDeleteAsync();
        await transaction.CommitAsync();
        if (removed > 0)
            await messenger.NotifySpaceRoles(id);
        return NoContent();
    }

    [HttpPut("spaces/{id:guid}/roles/order")]
    public async Task<IActionResult> ReorderRoles(Guid id, Guid[] orderedIds)
    {
        await access.ManageSpace(id, Me);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var roles = await db.SpaceRoles.Where(role => role.SpaceId == id)
            .ToDictionaryAsync(role => role.Id);
        if (roles.Count != orderedIds.Length || roles.Count > 1000
            || orderedIds.Distinct().Count() != roles.Count || orderedIds.Any(roleId => !roles.ContainsKey(roleId)))
            throw new ApiException(409, "Список ролей изменился. Откройте настройки ролей снова.");
        for (var index = 0; index < orderedIds.Length; index++)
            roles[orderedIds[index]].Position = orderedIds.Length - index;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return NoContent();
    }

    [HttpPut("spaces/{id:guid}/roles/{roleId:guid}/members/{userId:guid}")]
    public async Task<IActionResult> SetRoleAssignment(Guid id, Guid roleId, Guid userId, RoleAssignmentRequest request)
    {
        var space = await access.ManageSpace(id, Me);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var role = await db.SpaceRoles.FindAsync(id, roleId);
        if (await db.SpaceMembers.FindAsync(id, userId) is not { Active: true } || role is null)
            throw new ApiException(404, "Роль или участник не найдены.");
        if (role.CanAdminister)
            await RequireAdministrativeRoleAccess(space);
        var assignment = await db.SpaceRoleAssignments.FindAsync(id, userId, roleId);
        if (request.Assigned && assignment is null)
            db.SpaceRoleAssignments.Add(new() { SpaceId = id, UserId = userId, RoleId = roleId });
        if (!request.Assigned && assignment is not null)
            db.SpaceRoleAssignments.Remove(assignment);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return NoContent();
    }

    private async Task RequireAdministrativeRoleAccess(SpaceEntity space)
    {
        if (!await access.HasSpaceOwnerAuthority(space, Me))
            throw new ApiException(403, "Административными ролями управляет создатель или администратор сервера.");
    }

    public sealed record RoleAssignmentRequest(bool Assigned);
}

internal static class SpaceRolesControllerData
{
    public static IOrderedEnumerable<SpaceRoleInfo> InPriorityOrder(IEnumerable<SpaceRoleInfo> roles) =>
        roles.OrderByDescending(role => role.Position)
            .ThenBy(role => role.Name, StringComparer.Ordinal)
            .ThenBy(role => role.Id);

    public static SpaceRoleInfo Info(SpaceRoleEntity role) => new()
    {
        Id = role.Id,
        Name = role.Name,
        MentionId = role.MentionId,
        Color = role.Color,
        Position = role.Position,
        SeparateSection = role.SeparateSection,
        CanAdminister = role.CanAdminister,
        Section = role.SeparateSection ? role.Name : null,
    };

    public static async Task<(Guid UserId, SpaceRoleInfo Role)[]> Assigned(ChatDbContext db, Guid spaceId, Guid? userId = null)
    {
        var assignments = await db.SpaceRoleAssignments.Where(assignment =>
                assignment.SpaceId == spaceId && (userId == null || assignment.UserId == userId))
            .Join(db.SpaceRoles, row => new { row.SpaceId, Id = row.RoleId },
                role => new { role.SpaceId, role.Id }, (row, role) => new { row.UserId, Role = role })
            .ToArrayAsync();
        return assignments.Select(row => (row.UserId, Info(row.Role))).ToArray();
    }
}
