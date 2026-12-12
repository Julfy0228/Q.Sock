using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/spaces")]
public sealed class AdminSpacesController(ChatDbContext db, AccessService access, MessengerService messenger) : ControllerBase
{
    private Guid Me => User.UserId();
    public sealed record MemberChange(string Role);
    public sealed record AssignmentChange(bool Assigned);

    private async Task<SpaceEntity> RequireSpace(Guid id)
    {
        await access.Admin(Me);
        return await db.Spaces.FindAsync(id) ?? throw new ApiException(404, "Пространство не найдено.");
    }

    [HttpGet("{id:guid}")]
    public async Task<object> Detail(Guid id)
    {
        var space = await RequireSpace(id);
        var members = await db.SpaceMembers.AsNoTracking().Where(m => m.SpaceId == id && m.Active)
            .Join(db.Users, m => m.UserId, u => u.Id, (m,u) => new
            {
                m.UserId, u.UserName, u.DisplayName, u.IsSuspended, m.Role
            }).OrderBy(m => m.UserName).ToArrayAsync();
        var roles = SpaceRolesControllerData.InPriorityOrder(
            (await db.SpaceRoles.AsNoTracking().Where(r => r.SpaceId == id).ToArrayAsync())
            .Select(SpaceRolesControllerData.Info)).ToArray();
        var assignments = (await SpaceRolesControllerData.Assigned(db,id)).ToLookup(a => a.UserId, a => a.Role.Id);
        var channels = await db.Chats.AsNoTracking().Where(c => c.SpaceId == id && (c.Type == "channel" || c.Type == "room"))
            .OrderBy(c => c.ChannelPosition).ThenBy(c => c.Name)
            .Select(c => new { c.Id, c.Name, c.Type, c.Category, c.OwnerId }).ToArrayAsync();
        return new { space.Id, space.Name, space.OwnerId, roles, channels,
            members = members.Select(m => new { m.UserId, m.UserName, m.DisplayName, m.IsSuspended, m.Role,
                roleIds = assignments[m.UserId].ToArray() }) };
    }

    public sealed record OwnerChange(Guid UserId);

    [HttpPut("{id:guid}/owner")]
    public async Task<IActionResult> TransferOwner(Guid id, OwnerChange request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var space = await RequireSpace(id);
        var previousId = space.OwnerId;
        if (previousId == request.UserId) return NoContent();
        await access.User(request.UserId);
        var next = await db.SpaceMembers.FindAsync(id, request.UserId);
        if (next is not { Active: true })
            throw new ApiException(409, "Новый владелец должен быть активным участником пространства.");
        var previous = await db.SpaceMembers.FindAsync(id, previousId);
        if (previous is null)
            throw new ApiException(409, "Не найдена запись прежнего владельца.");
        space.OwnerId = next.UserId;
        previous.Role = "member";
        next.Role = "owner";

        // Transfer channels owned by the previous space owner; preserve independent owners.
        var channels = await db.Chats.Where(c => c.SpaceId == id).ToArrayAsync();
        foreach (var channel in channels)
        {
            if (channel.OwnerId == previousId) channel.OwnerId = next.UserId;
            var oldParticipant = await db.ChatParticipants.FindAsync(channel.Id, previousId);
            if (oldParticipant is not null && oldParticipant.Role == "owner")
                oldParticipant.Role = channel.OwnerId == previousId ? "owner" : "member";
            var newParticipant = await db.ChatParticipants.FindAsync(channel.Id, next.UserId);
            if (newParticipant is null)
            {
                newParticipant = new() { ChatId = channel.Id, UserId = next.UserId };
                db.ChatParticipants.Add(newParticipant);
            }
            newParticipant.Active = true;
            newParticipant.Role = channel.OwnerId == next.UserId ? "owner" : "moderator";
        }
        // Explicit administrative role grants remain independent of ownership.
        access.Audit(Me, "space.owner.transfer", $"{id}/{previousId}/{next.UserId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceMembershipChanged(id, [previousId, next.UserId]);
        foreach (var channel in channels) await messenger.NotifyChat(channel.Id, "members");
        return NoContent();
    }

    [HttpPut("{id:guid}/channels/{channelId:guid}/owner")]
    public async Task<IActionResult> TransferChannelOwner(Guid id, Guid channelId, OwnerChange request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireSpace(id);
        var channel = await db.Chats.SingleOrDefaultAsync(c => c.Id == channelId && c.SpaceId == id
            && (c.Type == "channel" || c.Type == "room"))
            ?? throw new ApiException(404, "Канал не найден.");
        if (channel.OwnerId == request.UserId) return NoContent();
        await access.User(request.UserId);
        var member = await db.SpaceMembers.FindAsync(id, request.UserId);
        if (member is not { Active: true })
            throw new ApiException(409, "Новый владелец должен быть активным участником пространства.");
        var previousId = channel.OwnerId;
        var previous = await db.ChatParticipants.FindAsync(channelId, previousId);
        var previousMembership = await db.SpaceMembers.FindAsync(id, previousId);
        if (previous is not null)
            previous.Role = previousMembership?.Role == "moderator" || previousMembership?.Role == "owner" ? "moderator" : "member";
        var next = await db.ChatParticipants.FindAsync(channelId, request.UserId);
        if (next is null)
        {
            next = new() { ChatId = channelId, UserId = request.UserId };
            db.ChatParticipants.Add(next);
        }
        next.Active = true;
        next.Role = "owner";
        channel.OwnerId = request.UserId;
        access.Audit(Me, "channel.owner.transfer", $"{channelId}/{previousId}/{request.UserId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifyChat(channelId, "members");
        return NoContent();
    }

    [HttpPut("{id:guid}/name")]
    public async Task<IActionResult> Rename(Guid id, NamedRequest request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var space = await RequireSpace(id);
        space.Name = MessengerController.ValidName(request.Name);
        access.Audit(Me, "space.name.update", id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        var members = await db.SpaceMembers.Where(m => m.SpaceId == id && m.Active).Select(m => m.UserId).ToArrayAsync();
        await messenger.NotifySpaceMembershipChanged(id, members);
        return NoContent();
    }

    [HttpPut("{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> SetMember(Guid id, Guid userId, MemberChange request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var space = await RequireSpace(id);
        if (request.Role is not ("member" or "moderator"))
            throw new ApiException(400, "Некорректная роль.");
        if (space.OwnerId == userId) throw new ApiException(409, "Нельзя менять роль владельца.");
        await access.User(userId);
        var member = await db.SpaceMembers.FindAsync(id,userId);
        if (member is null)
        {
            member = new() { SpaceId = id, UserId = userId };
            db.SpaceMembers.Add(member);
        }
        if (!member.Active)
            await db.SpaceRoleAssignments.Where(a => a.SpaceId == id && a.UserId == userId).ExecuteDeleteAsync();
        member.Role = request.Role;
        member.Active = true;
        var channels = await db.Chats.Where(c => c.SpaceId == id).ToArrayAsync();
        foreach (var channel in channels)
        {
            var participant = await db.ChatParticipants.FindAsync(channel.Id,userId);
            if (participant is null)
            {
                participant = new() { ChatId = channel.Id, UserId = userId };
                db.ChatParticipants.Add(participant);
            }
            participant.Role = channel.OwnerId == userId ? "owner" : request.Role;
            participant.Active = true;
        }
        access.Audit(Me, "space.member.update", $"{id}/{userId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceMembershipChanged(id,userId);
        foreach (var channel in channels) await messenger.NotifyChat(channel.Id,"members");
        return NoContent();
    }

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> RemoveMember(Guid id, Guid userId)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        var space = await RequireSpace(id);
        if (space.OwnerId == userId || await db.Chats.AnyAsync(c => c.SpaceId == id && c.OwnerId == userId))
            throw new ApiException(409, "Сначала передайте владение пространством или каналом.");
        var member = await db.SpaceMembers.FindAsync(id,userId)
            ?? throw new ApiException(404, "Участник не найден.");
        member.Active = false;
        await db.SpaceRoleAssignments.Where(a => a.SpaceId == id && a.UserId == userId).ExecuteDeleteAsync();
        var channels = await db.Chats.Where(c => c.SpaceId == id).Select(c => c.Id).ToArrayAsync();
        await db.ChatParticipants.Where(p => channels.Contains(p.ChatId) && p.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Active,false));
        access.Audit(Me,"space.member.remove",$"{id}/{userId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceMembershipChanged(id,userId);
        foreach (var channel in channels) await messenger.NotifyChat(channel,"members");
        return NoContent();
    }

    [HttpPost("{id:guid}/roles")]
    public async Task<SpaceRoleInfo> SaveRole(Guid id, SpaceRoleInfo request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireSpace(id);
        var name = request.Name?.Trim() ?? "";
        var color = string.IsNullOrWhiteSpace(request.Color) ? null : request.Color.Trim();
        if (name.Length is < 1 or > 64 || request.Position is < 1 or > 1000 ||
            (color is not null && (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(Uri.IsHexDigit))))
            throw new ApiException(400, "Проверьте название, цвет и приоритет роли (1–1000).");
        var creating = request.Id == Guid.Empty;
        var role = creating ? new SpaceRoleEntity { SpaceId = id, Id = Guid.NewGuid() }
            : await db.SpaceRoles.FindAsync(id, request.Id)
                ?? throw new ApiException(404, "Роль не найдена.");
        role.Name = name;
        role.Color = color;
        role.Position = request.Position;
        role.SeparateSection = request.SeparateSection;
        role.CanAdminister = request.CanAdminister;
        if (creating) db.SpaceRoles.Add(role);
        access.Audit(Me, creating ? "space.role.create" : "space.role.update", $"{id}/{role.Id}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return SpaceRolesControllerData.Info(role);
    }

    [HttpDelete("{id:guid}/roles/{roleId:guid}")]
    public async Task<IActionResult> DeleteRole(Guid id, Guid roleId)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireSpace(id);
        var role = await db.SpaceRoles.FindAsync(id, roleId)
            ?? throw new ApiException(404, "Роль не найдена.");
        db.SpaceRoles.Remove(role);
        access.Audit(Me, "space.role.delete", $"{id}/{roleId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return NoContent();
    }

    [HttpPut("{id:guid}/roles/{roleId:guid}/members/{userId:guid}")]
    public async Task<IActionResult> AssignRole(Guid id, Guid roleId, Guid userId, AssignmentChange request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireSpace(id);
        if (await db.SpaceMembers.FindAsync(id,userId) is not { Active:true }
            || !await db.SpaceRoles.AnyAsync(r => r.SpaceId == id && r.Id == roleId))
            throw new ApiException(404,"Роль или участник не найдены.");
        var assignment = await db.SpaceRoleAssignments.FindAsync(id,userId,roleId);
        if (request.Assigned && assignment is null)
            db.SpaceRoleAssignments.Add(new() { SpaceId = id, UserId = userId, RoleId = roleId });
        else if (!request.Assigned && assignment is not null)
            db.SpaceRoleAssignments.Remove(assignment);
        else return NoContent();
        access.Audit(Me,"space.role.assign",$"{id}/{roleId}/{userId}");
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifySpaceRoles(id);
        return NoContent();
    }

    [HttpPut("{id:guid}/channels/{channelId:guid}/name")]
    public async Task<IActionResult> RenameChannel(Guid id, Guid channelId, NamedRequest request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await RequireSpace(id);
        var channel = await db.Chats.SingleOrDefaultAsync(c => c.Id == channelId && c.SpaceId == id
            && (c.Type == "channel" || c.Type == "room"))
            ?? throw new ApiException(404,"Канал не найден.");
        channel.Name = MessengerController.ValidName(request.Name);
        access.Audit(Me,"channel.name.update",channelId);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        await messenger.NotifyChat(channelId,"details");
        return NoContent();
    }
}
