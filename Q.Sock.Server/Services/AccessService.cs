using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed class AccessService(ChatDbContext db, IConfiguration? configuration = null) : IPluginAccess
{
    async Task<UserRole> IPluginAccess.GetUserRole(Guid userId) => (await User(userId)).Role;

    async Task<bool> IPluginAccess.CanManageSpace(Guid spaceId, Guid userId, CancellationToken token) =>
        (await User(userId)).Role == UserRole.Admin || await SpaceManagers(userId).ContainsAsync(spaceId, token);

    Task IPluginAccess.RequireAdmin(Guid userId) => Admin(userId);

    async Task IPluginAccess.RequireChat(Guid chatId, Guid userId) => await Chat(chatId, userId);

    async Task IPluginAccess.RequireSpaceManagement(Guid spaceId, Guid userId) => await ManageSpace(spaceId, userId);

    async Task<PluginChat> IPluginAccess.RequireChatManagement(Guid chatId, Guid userId)
    {
        var chat = await ManageChat(chatId, userId);
        return new(chat.Id, chat.SpaceId, chat.Type);
    }

    public async Task<UserEntity> User(Guid id) =>
        await db.Users.FindAsync(id) is { IsSuspended: false } u
            ? u
            : throw new ApiException(403, "Аккаунт недоступен.");

    public async Task Admin(Guid id)
    {
        if ((await User(id)).Role != UserRole.Admin)
            throw new ApiException(403, "Только администратор сервера.");
    }

    public async Task<ChatParticipantEntity> Chat(Guid chatId, Guid userId, bool write = false)
    {
        await User(userId);
        var p = await db.ChatParticipants.FindAsync(chatId, userId);
        if (p is not { Active: true })
            throw new ApiException(403, "Нет доступа к чату.");
        if (write && !p.CanWrite)
            throw new ApiException(403, "Отправка сообщений ограничена модератором.");
        return p;
    }

    public async Task<ChatEntity> ManageChat(Guid chatId, Guid userId)
    {
        var p = await Chat(chatId, userId);
        var chat =
            await db.Chats.FindAsync(chatId) ?? throw new ApiException(404, "Чат не найден.");
        if (p.Role is not ("owner" or "moderator") && (await User(userId)).Role != UserRole.Admin &&
            (chat.SpaceId is not Guid spaceId || !await SpaceManagers(userId).ContainsAsync(spaceId)))
            throw new ApiException(403, "Недостаточно прав.");
        return chat;
    }

    public async Task<bool> CanModerateMessages(Guid chatId, Guid userId)
    {
        var participant = await Chat(chatId, userId);
        var chat = await db.Chats.FindAsync(chatId);
        if (chat?.Type == "direct")
            return false;
        if (participant.Role is "owner" or "moderator" || (await User(userId)).Role == UserRole.Admin)
            return true;
        return chat?.SpaceId is Guid spaceId && await SpaceManagers(userId).ContainsAsync(spaceId);
    }

    public async Task<SpaceEntity> ManageSpace(Guid spaceId, Guid userId)
    {
        var space =
            await db.Spaces.FindAsync(spaceId)
            ?? throw new ApiException(404, "Пространство не найдено.");
        var user = await User(userId);
        var allowed = user.Role == UserRole.Admin
            ? await db.SpaceMembers.AnyAsync(member => member.SpaceId == spaceId && member.UserId == userId && member.Active)
            : await SpaceManagers(userId).ContainsAsync(spaceId);
        if (!allowed)
            throw new ApiException(403, "Недостаточно прав.");
        return space;
    }

    public IQueryable<Guid> SpaceManagers(Guid userId, bool includeModerators = true) =>
        db.SpaceMembers.Where(member => member.UserId == userId && member.Active &&
            (member.Role == "owner" || includeModerators && member.Role == "moderator" ||
                db.SpaceRoleAssignments.Any(assignment => assignment.SpaceId == member.SpaceId &&
                    assignment.UserId == userId && db.SpaceRoles.Any(role => role.SpaceId == member.SpaceId &&
                        role.Id == assignment.RoleId && role.CanAdminister))))
            .Select(member => member.SpaceId);

    public async Task<bool> HasSpaceOwnerAuthority(SpaceEntity space, Guid userId) =>
        (await User(userId)).Role == UserRole.Admin || space.OwnerId == userId;

    public async Task EnsureSpaceMemberManagement(SpaceEntity space, Guid actor, Guid target, bool grantsModerator = false)
    {
        if (space.OwnerId == target || target == actor)
            throw new ApiException(403, "Нельзя менять владельца или собственные права.");
        var globalAdmin = (await User(actor)).Role == UserRole.Admin;
        if (!globalAdmin && await db.Users.AnyAsync(user => user.Id == target && user.Role == UserRole.Admin))
            throw new ApiException(403, "Нельзя ограничить администратора сервера.");
        if (!globalAdmin && space.OwnerId != actor &&
            (grantsModerator || !await SpaceManagers(actor, includeModerators: false).ContainsAsync(space.Id) ||
                await SpaceManagers(target).ContainsAsync(space.Id)))
            throw new ApiException(403, "Недостаточно прав для управления этим участником.");
    }

    public async Task EnsureSpaceChatTarget(ChatEntity chat, Guid actor, Guid target)
    {
        if (chat.SpaceId is not Guid spaceId || (await User(actor)).Role == UserRole.Admin)
            return;
        var owner = await db.Spaces.Where(space => space.Id == spaceId)
            .Select(space => space.OwnerId).SingleAsync();
        if (target == owner || await db.Users.AnyAsync(user => user.Id == target && user.Role == UserRole.Admin)
            || actor != owner && await SpaceManagers(target).ContainsAsync(spaceId))
            throw new ApiException(403, "Недостаточно прав для управления этим участником.");
    }

    public async Task<ServerPolicy> Policy() =>
        await db.Settings.FindAsync("policy") is { } row
            ? System.Text.Json.JsonSerializer.Deserialize<ServerPolicy>(row.Json) ?? ConfiguredPolicy()
            : ConfiguredPolicy();

    private ServerPolicy ConfiguredPolicy() => configuration?.GetSection("Policy").Get<ServerPolicy>() ?? new();

    public void Audit(Guid? actor, string action, object target) =>
        db.AuditLog.Add(
            new()
            {
                ActorId = actor,
                Action = action,
                Target = target.ToString() ?? "",
            }
        );

    public static string Pair(Guid a, Guid b) =>
        string.Join(":", new[] { a.ToString("N"), b.ToString("N") }.Order(StringComparer.Ordinal));
}
