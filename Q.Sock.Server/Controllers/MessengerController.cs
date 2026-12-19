using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api")]
public sealed class MessengerController(
    ChatDbContext db,
    AccessService access,
    UserManager<UserEntity> userManager,
    MessengerService messenger,
    IWebHostEnvironment env,
    IConfiguration configuration,
    ILogger<MessengerController> logger,
    S3AttachmentStorage? objects = null
) : ControllerBase
{
    private Guid Me => User.UserId();

    public sealed record SharedChat(Guid Id, string Name);

    public sealed record PublicUserProfile(Guid Id, string UserName, string DisplayName, string CustomStatus,
        string AboutMe, Guid? AvatarVersion, DateTime? RegisteredAtUtc, DateOnly? FirstKnownDate,
        string? BannerColor, Guid? BannerImageVersion, SharedChat[] CommonChats);

    [HttpGet("me")]
    public async Task<Profile> MeInfo() => ToProfile(await access.User(Me));

    [HttpPatch("me")]
    public async Task<ActionResult<Profile>> UpdateMe(ProfileUpdateRequest request)
    {
        var user = await access.User(Me);
        user.UserName = request.UserName.Trim().ToLowerInvariant();
        user.DisplayName = request.DisplayName.Trim();
        var status = request.CustomStatus?.Trim();
        var statusChanged = status is not null && status != user.CustomStatus;
        if (statusChanged)
            user.CustomStatus = status!;
        if (request.AboutMe is not null)
            user.AboutMe = request.AboutMe.Trim();
        if (request.Banner is { } banner) user.BannerColor = string.IsNullOrEmpty(banner.Color) ? null : banner.Color;

        IdentityResult result;
        try
        {
            result = await userManager.UpdateAsync(user);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            return Conflict(new { error = "Этот логин уже занят." });
        }

        if (result.Succeeded)
        {
            if (statusChanged)
                await messenger.NotifyCustomStatus(user.Id);
            return Ok(ToProfile(user));
        }

        var error = result.Errors.First();
        if (error.Code is nameof(IdentityErrorDescriber.DuplicateUserName) or nameof(IdentityErrorDescriber.ConcurrencyFailure))
            return Conflict(new { error = error.Description });
        ModelState.AddModelError(nameof(request.UserName), error.Description);
        return ValidationProblem(ModelState);
    }

    private static Profile ToProfile(UserEntity user) => new()
    {
        Id = user.Id,
        UserName = user.UserName!,
        DisplayName = user.DisplayName,
        CustomStatus = user.CustomStatus,
        AboutMe = user.AboutMe,
        AvatarVersion = user.AvatarVersion,
        BannerImageVersion = user.BannerImageVersion,
        Role = user.Role,
    };

    [HttpGet("users")]
    public async Task<object> Users([FromQuery] string? search = null)
    {
        await access.User(Me);
        var query = (search ?? "").Trim();
        var handleOnly = query.StartsWith('@');
        var text = handleOnly ? query.TrimStart('@').Trim() : query;
        if (text.Length == 0)
            return Array.Empty<Profile>();

        var login = userManager.NormalizeName(text);
        var users = db.Users.AsQueryable();
        if (handleOnly)
        {
            users = users.Where(user => user.NormalizedUserName != null && user.NormalizedUserName.StartsWith(login!));
        }
        else
        {
            ((SqliteConnection)db.Database.GetDbConnection()).CreateFunction<string, string, bool>(
                "qsock_profile_contains", (name, value) => name.Contains(value, StringComparison.OrdinalIgnoreCase),
                isDeterministic: true);
            users = db.Users.FromSqlInterpolated($"""
                SELECT * FROM "AspNetUsers"
                WHERE instr("NormalizedUserName", {login}) = 1 OR qsock_profile_contains("DisplayName", {text})
                """);
        }

        return await users.AsNoTracking()
            .Where(user => !user.IsSuspended)
            .OrderByDescending(user => user.NormalizedUserName == login)
            .ThenBy(user => user.UserName)
            .Take(25)
            .Select(user => new { user.Id, user.UserName, user.DisplayName, user.AvatarVersion })
            .ToArrayAsync();
    }

    [HttpGet("users/{id:guid}/profile")]
    public async Task<PublicUserProfile> PublicProfile(Guid id)
    {
        await access.User(Me);
        var user = await access.User(id);
        var displayName = DisplayName(user);
        var common = id == Me ? [] : await db.Chats
            .Where(chat => chat.SpaceId == null && (chat.Type == "direct" || chat.Type == "group")
                && db.ChatParticipants.Any(p => p.Active && p.ChatId == chat.Id && p.UserId == Me)
                && db.ChatParticipants.Any(p => p.Active && p.ChatId == chat.Id && p.UserId == id))
            .OrderBy(chat => chat.Name)
            .Select(chat => new SharedChat(chat.Id, chat.Type == "direct" ? displayName : chat.Name))
            .ToArrayAsync();
        var registered = user.RegisteredAtUtc is { } time
            ? DateTime.SpecifyKind(time, DateTimeKind.Utc)
            : (DateTime?)null;
        DateOnly? firstKnownDate = null;
        if (registered is null)
        {
            var earliest = await db.DeviceSessions.Where(session => session.UserId == id)
                .MinAsync(session => (DateTime?)session.CreatedAtUtc);
            if (earliest is { } date)
                firstKnownDate = DateOnly.FromDateTime(date);
        }

        return new PublicUserProfile(user.Id, user.UserName!, displayName, user.CustomStatus, user.AboutMe,
            user.AvatarVersion, registered, firstKnownDate, user.BannerColor, user.BannerImageVersion, common);
    }

    [HttpGet("users/contacts")]
    public async Task<Profile[]> DirectContacts()
    {
        await access.User(Me);
        return await db.Users.AsNoTracking()
            .Where(user => user.Id != Me && !user.IsSuspended &&
                db.Chats.Any(chat => chat.Type == "direct" &&
                    db.ChatParticipants.Any(member => member.ChatId == chat.Id && member.Active && member.UserId == Me) &&
                    db.ChatParticipants.Any(member => member.ChatId == chat.Id && member.Active && member.UserId == user.Id)))
            .OrderBy(user => user.UserName)
            .Select(user => new Profile { Id = user.Id, UserName = user.UserName!, DisplayName = user.DisplayName, AvatarVersion = user.AvatarVersion })
            .ToArrayAsync();
    }

    [HttpGet("chats")]
    public async Task<object> Chats()
    {
        var user = await access.User(Me);
        var managedSpaces = access.SpaceManagers(Me);
        var result = await db
            .Chats.AsNoTracking()
            .Join(
                db.ChatParticipants.Where(x => x.UserId == Me && x.Active),
                c => c.Id,
                p => p.ChatId,
                (c, p) =>
                    new ChatInfo
                    {
                        Id = c.Id,
                        Name =
                            c.Type == "direct"
                                ? db.ChatParticipants.Where(other =>
                                        other.ChatId == c.Id && other.UserId != Me && other.Active
                                    )
                                    .Join(
                                        db.Users,
                                        other => other.UserId,
                                        user => user.Id,
                                        (other, user) =>
                                            user.DisplayName == ""
                                                ? user.UserName!
                                                : user.DisplayName
                                    )
                                    .FirstOrDefault()
                                    ?? c.Name
                                : c.Name,
                        Type = c.Type,
                        SpaceId = c.SpaceId,
                        Description = c.Description,
                        Icon = c.Icon,
                        Category = c.Category,
                        ChannelPosition = c.ChannelPosition,
                        CanWrite = p.CanWrite,
                        CanModerateMessages = c.Type != "direct" && (p.Role == "owner" || p.Role == "moderator" ||
                            user.Role == UserRole.Admin || c.SpaceId.HasValue && managedSpaces.Contains(c.SpaceId.Value)),
                        DiscussionChannelId = db.Chats.Any(channel =>
                            channel.Id == c.DiscussionChannelId && channel.Type == "channel" && channel.SpaceId == c.SpaceId &&
                            db.ChatParticipants.Any(member => member.ChatId == channel.Id && member.UserId == Me && member.Active))
                            ? c.DiscussionChannelId : null,
                        DirectUserId = c.Type == "direct" ? db.ChatParticipants
                            .Where(other => other.ChatId == c.Id && other.UserId != Me && other.Active)
                            .Select(other => (Guid?)other.UserId).FirstOrDefault() : null,
                        CanManage = p.Role == "owner" || p.Role == "moderator" || user.Role == UserRole.Admin ||
                            c.SpaceId.HasValue && managedSpaces.Contains(c.SpaceId.Value),
                    }
            )
            .ToArrayAsync();
        var directUsers = result.Where(chat => chat.DirectUserId.HasValue)
            .Select(chat => chat.DirectUserId!.Value).Distinct().ToArray();
        var avatars = await db.Users.Where(user => directUsers.Contains(user.Id))
            .ToDictionaryAsync(user => user.Id, user => user.AvatarVersion);
        var groups = result.Where(chat => chat.Type == "group").Select(chat => chat.Id).ToArray();
        var groupAvatars = await db.ChatParticipants.Where(member => member.Active && member.UserId != Me &&
                groups.Contains(member.ChatId))
            .Join(db.Users.Where(user => !user.IsSuspended), member => member.UserId, user => user.Id,
                (member, user) => new { member.ChatId, user.Id, user.UserName, user.DisplayName, user.AvatarVersion })
            .OrderBy(item => item.UserName).ThenBy(item => item.Id).ToArrayAsync();
        var groupMembers = groupAvatars.GroupBy(item => item.ChatId).ToDictionary(group => group.Key,
            group => group.Take(3).Select(item => new ChatAvatarMember
            {
                UserId = item.Id, Name = item.DisplayName == "" ? item.UserName! : item.DisplayName,
                AvatarVersion = item.AvatarVersion,
            }).ToArray());
        var previews = await db
            .Database.SqlQuery<ChatListPreview>(
                $"""
                SELECT c."Id" AS "ChatId",
                    (SELECT CASE WHEN substr(trim(m."Text"),1,3) = char(96,96,96) AND instr(substr(trim(m."Text"),4), char(96,96,96)) = length(trim(m."Text"))-5 THEN 'Код'
                        WHEN m."Text" = '' THEN (SELECT CASE
                            WHEN count(DISTINCT a."Kind") > 1 THEN 'Вложения'
                            WHEN min(a."Kind") = 'image' THEN CASE WHEN count(*) = 1 THEN 'Изображение' ELSE 'Изображения' END
                            WHEN min(a."Kind") = 'voice' THEN 'Голосовое сообщение'
                            WHEN min(a."Kind") = 'music' THEN 'Музыка'
                            WHEN count(*) > 1 THEN 'Файлы' ELSE 'Файл' END
                            FROM "Attachments" a WHERE a."MessageId" = m."Id") ELSE substr(m."Text", 1, 100) END
                        FROM "Messages" m WHERE m."ChatId" = c."Id" AND m."DeletedAtUtc" IS NULL
                        ORDER BY m."SentAt" DESC, m.rowid DESC LIMIT 1) AS "LastMessagePreview",
                    (SELECT trim(m."Text") = '' OR (substr(trim(m."Text"),1,3) = char(96,96,96) AND instr(substr(trim(m."Text"),4),char(96,96,96)) = length(trim(m."Text"))-5)
                        FROM "Messages" m WHERE m."ChatId" = c."Id" AND m."DeletedAtUtc" IS NULL
                        ORDER BY m."SentAt" DESC, m.rowid DESC LIMIT 1) AS "IsMediaPreview",
                    (SELECT m."SentAt" FROM "Messages" m
                        WHERE m."ChatId" = c."Id" AND m."DeletedAtUtc" IS NULL
                        ORDER BY m."SentAt" DESC, m.rowid DESC LIMIT 1) AS "LastMessageAt",
                    (SELECT COUNT(*) FROM "Messages" m
                        WHERE m."ChatId" = c."Id" AND m."DeletedAtUtc" IS NULL AND m."SenderId" <> {Me}
                        AND NOT EXISTS(SELECT 1 FROM "MessageReceipts" r WHERE r."MessageId" = m."Id" AND r."UserId" = {Me})) AS "UnreadCount"
                FROM "Chats" c JOIN "ChatParticipants" p ON p."ChatId" = c."Id"
                WHERE p."UserId" = {Me} AND p."Active" = 1
                """
            )
            .ToDictionaryAsync(preview => preview.ChatId);
        foreach (var chat in result)
        {
            if (chat.DirectUserId is { } other)
                chat.AvatarVersion = avatars.GetValueOrDefault(other);
            chat.AvatarMembers = groupMembers.GetValueOrDefault(chat.Id) ?? [];
            if (chat.Type == "room")
                continue;
            if (!previews.TryGetValue(chat.Id, out var preview))
                continue;
            chat.LastMessagePreview = preview.LastMessagePreview ?? "";
            chat.IsMediaPreview = preview.IsMediaPreview == true;
            chat.LastMessageAt = preview.LastMessageAt;
            chat.UnreadCount = preview.UnreadCount;
        }
        return result.OrderByDescending(chat => chat.LastMessageAt).ThenBy(chat => chat.Name);
    }

    [HttpPost("chats")]
    public async Task<object> CreateChat(CreateChat r)
    {
        if (r.Type is not ("direct" or "group" or "channel" or "room"))
            throw new ApiException(400, "Неизвестный вид чата.");
        if (r.Type is "channel" or "room" && r.SpaceId == null)
            throw new ApiException(400, "Канал и комната должны принадлежать пространству.");
        if (r.Type is "direct" or "group" && r.SpaceId != null)
            throw new ApiException(
                400,
                "Личные и групповые чаты существуют отдельно от пространств."
            );
        var ids = r.UserIds.Append(Me).Distinct().ToArray();
        if (
            ids.Length > 200
            || await db.Users.CountAsync(x => ids.Contains(x.Id) && !x.IsSuspended) != ids.Length
        )
            throw new ApiException(400, "Проверьте участников.");
        string? pair = null;
        if (r.Type == "direct")
        {
            if (ids.Length != 2)
                throw new ApiException(400, "В личном чате два участника.");
            pair = AccessService.Pair(ids[0], ids[1]);
            var found = await db.Chats.SingleOrDefaultAsync(x => x.DirectKey == pair);
            if (found != null)
                return new { id = found.Id };
        }
        var space = r.SpaceId == null ? null : await access.ManageSpace(r.SpaceId.Value, Me);
        if (r.DiscussionChannelId.HasValue && r.Type != "room")
            throw new ApiException(400, "Обсуждение можно привязать только к голосовой комнате.");
        if (r.Type == "room") await ValidateDiscussion(r.SpaceId, r.DiscussionChannelId);
        var name = r.Name.Trim();
        if (name.Length > 100 || (name.Length == 0 && r.Type != "direct"))
            throw new ApiException(400, "Название: 1–100 символов.");
        if (r.Type == "direct")
            name = string.Join(
                " ↔ ",
                await db.Users.Where(x => ids.Contains(x.Id)).Select(x => x.UserName).ToArrayAsync()
            );
        var chat = new ChatEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = Me,
            Name = name,
            Type = r.Type,
            SpaceId = r.SpaceId,
            DirectKey = pair,
            DiscussionChannelId = r.DiscussionChannelId,
        };
        if (chat.Type != "direct")
            SetChatDetails(chat, r);
        db.Chats.Add(chat);
        if (space != null)
            ids = await db
                .SpaceMembers.Where(x => x.SpaceId == space.Id && x.Active)
                .Select(x => x.UserId)
                .ToArrayAsync();
        foreach (var id in ids)
            db.ChatParticipants.Add(
                new()
                {
                    ChatId = chat.Id,
                    UserId = id,
                    Role = id == Me ? "owner" : "member",
                }
            );
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException) when (pair != null)
        {
            db.ChangeTracker.Clear();
            return new { id = (await db.Chats.SingleAsync(x => x.DirectKey == pair)).Id };
        }
        try
        {
            await messenger.NotifyChat(chat.Id, "chats");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Chat {ChatId} was saved but the workspace notification failed", chat.Id);
        }
        return new { id = chat.Id };
    }

    [HttpPatch("chats/{id:guid}")]
    public async Task<object> Rename(Guid id, NamedRequest r)
    {
        var c = await access.ManageChat(id, Me);
        if (c.Type == "direct")
            throw new ApiException(403, "Название этого чата управляется автоматически.");
        c.Name = ValidName(r.Name);
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "chats");
        return c;
    }

    [HttpPut("chats/{id:guid}/discussion")]
    public async Task<IActionResult> SetDiscussion(Guid id, RoomDiscussionRequest request)
    {
        var room = await access.ManageChat(id, Me);
        if (room.Type != "room")
            throw new ApiException(400, "Обсуждение можно привязать только к голосовой комнате.");
        await ValidateDiscussion(room.SpaceId, request.DiscussionChannelId);
        room.DiscussionChannelId = request.DiscussionChannelId;
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "chats");
        return NoContent();
    }

    private async Task ValidateDiscussion(Guid? spaceId, Guid? channelId)
    {
        if (channelId is not { } id)
            throw new ApiException(400, "Выберите текстовый канал для обсуждения.");
        if (spaceId is null || !await db.Chats.AnyAsync(channel =>
            channel.Id == id && channel.SpaceId == spaceId && channel.Type == "channel"))
            throw new ApiException(400, "Выберите текстовый канал из этого пространства.");
        await access.Chat(id, Me);
    }

    [HttpDelete("chats/{id:guid}")]
    public async Task<IActionResult> DeleteChat(Guid id)
    {
        Guid[] members;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await access.Chat(id, Me);
            var chat = await db.Chats.FindAsync(id) ?? throw new ApiException(404, "Чат не найден.");
            if (chat.Type != "direct") await access.ManageChat(id, Me);
            if (await db.Chats.AnyAsync(room => room.DiscussionChannelId == id))
                throw new ApiException(409, "Сначала перенесите обсуждение комнаты в другой канал.");
            members = await db.ChatParticipants.Where(member => member.ChatId == id && member.Active)
                .Select(member => member.UserId).ToArrayAsync();
            db.Chats.Remove(chat);
            access.Audit(Me, "chat.delete", id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await messenger.NotifyChatDeleted(id, members);
        return NoContent();
    }

    [HttpGet("chats/{id:guid}/members")]
    public async Task<object> Members(Guid id)
    {
        await access.Chat(id, Me);
        var c = await db.Chats.FindAsync(id);
        var rows = await db
            .ChatParticipants.Where(x => x.ChatId == id && x.Active)
            .Join(
                db.Users.Where(user => !user.IsSuspended),
                p => p.UserId,
                u => u.Id,
                (p, u) =>
                    new MemberInfo
                    {
                        UserId = u.Id,
                        UserName = u.UserName!,
                        DisplayName = u.DisplayName,
                        CustomStatus = u.CustomStatus,
                        AvatarVersion = u.AvatarVersion,
                        Role = p.Role,
                        ServerRole = u.Role,
                        CanWrite = p.CanWrite,
                        CanSpeak = p.CanSpeak,
                        CanConnect = p.CanConnect,
                        CanShare = p.CanShare,
                    }
            )
            .ToArrayAsync();
        if (c?.SpaceId is Guid spaceId)
        {
            var roles = (await SpaceRolesControllerData.Assigned(db, spaceId)).ToLookup(row => row.UserId, row => row.Role);
            foreach (var member in rows)
                member.Roles = SpaceRolesControllerData.InPriorityOrder(roles[member.UserId]).ToArray();
        }
        return rows;
    }

    [HttpPut("chats/{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> Member(Guid id, Guid userId, MemberUpdate r)
    {
        var c = await access.ManageChat(id, Me);
        if (c.Type == "direct")
            throw new ApiException(403, "Состав личного чата неизменен.");
        if (r.Role is not ("member" or "moderator"))
            throw new ApiException(400, "Назначать можно участника или модератора.");
        await access.EnsureSpaceChatTarget(c, Me, userId);
        var p = await db.ChatParticipants.FindAsync(id, userId);
        if (p?.Role == "owner" || userId == Me)
            throw new ApiException(403, "Нельзя менять владельца или собственные права.");
        if (
            r.Role == "moderator"
            && p?.Role != "moderator"
            && (await access.Chat(id, Me)).Role != "owner"
            && (await access.User(Me)).Role != UserRole.Admin
        )
            throw new ApiException(403, "Модератора назначает владелец.");
        if (
            p?.Role == "moderator"
            && (await access.Chat(id, Me)).Role != "owner"
            && (await access.User(Me)).Role != UserRole.Admin
        )
            throw new ApiException(403, "Модератора меняет владелец.");
        await access.User(userId);
        if (
            c.SpaceId is Guid gid
            && !await db.SpaceMembers.AnyAsync(x =>
                x.SpaceId == gid && x.UserId == userId && x.Active
            )
        )
            throw new ApiException(403, "Сначала добавьте участника в пространство.");
        var joined = p is not { Active: true };
        if (p == null)
        {
            p = new() { ChatId = id, UserId = userId };
            db.ChatParticipants.Add(p);
        }
        p.Role = r.Role;
        p.Active = true;
        p.CanWrite = r.CanWrite;
        p.CanSpeak = r.CanSpeak;
        p.CanConnect = r.CanConnect;
        p.CanShare = r.CanShare;
        if (joined)
        {
            var user = await access.User(userId);
            await messenger.AddSystemMessage(id, Me, $"добавил(а) {DisplayName(user)}.");
        }
        access.Audit(Me, "member.permissions", $"{id}/{userId}");
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "permissions", new { userId });
        return NoContent();
    }

    [HttpPatch("chats/{id:guid}/members/{userId:guid}/permissions")]
    public async Task<IActionResult> UpdateMemberPermissions(Guid id, Guid userId, MemberPermissionUpdate request)
    {
        var chat = await access.ManageChat(id, Me);
        if (chat.Type == "direct")
            throw new ApiException(403, "Разрешения личного чата неизменны.");
        await access.EnsureSpaceChatTarget(chat, Me, userId);
        var member = await db.ChatParticipants.FindAsync(id, userId);
        if (member is not { Active: true })
            throw new ApiException(404, "Участник не найден.");
        if (member.Role == "owner" || userId == Me)
            throw new ApiException(403, "Нельзя менять владельца или собственные права.");
        if (member.Role == "moderator"
            && (await access.Chat(id, Me)).Role != "owner" && (await access.User(Me)).Role != UserRole.Admin)
            throw new ApiException(403, "Модератора меняет владелец.");

        member.CanWrite = request.CanWrite ?? member.CanWrite;
        member.CanSpeak = request.CanSpeak ?? member.CanSpeak;
        member.CanConnect = request.CanConnect ?? member.CanConnect;
        member.CanShare = request.CanShare ?? member.CanShare;
        access.Audit(Me, "member.permissions", $"{id}/{userId}");
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "permissions", new { userId });
        return NoContent();
    }

    public sealed record MemberPermissionUpdate(bool? CanWrite, bool? CanSpeak, bool? CanConnect, bool? CanShare);

    [HttpDelete("chats/{id:guid}/members/{userId:guid}")]
    public async Task<IActionResult> Remove(Guid id, Guid userId)
    {
        var c = await access.ManageChat(id, Me);
        if (c.Type == "direct")
            throw new ApiException(403, "Состав этого чата управляется автоматически.");
        await access.EnsureSpaceChatTarget(c, Me, userId);
        var p =
            await db.ChatParticipants.FindAsync(id, userId)
            ?? throw new ApiException(404, "Участник не найден.");
        if (
            p.Role == "owner"
            || p.Role == "moderator" && (await access.Chat(id, Me)).Role != "owner" && (await access.User(Me)).Role != UserRole.Admin
        )
            throw new ApiException(403, "Недостаточно прав.");
        if (!p.Active)
            return NoContent();
        p.Active = false;
        var user = await db.Users.SingleAsync(u => u.Id == userId);
        await messenger.AddSystemMessage(id, Me, $"удалил(а) {DisplayName(user)} из чата.");
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "members");
        return NoContent();
    }

    [HttpGet("chats/{id:guid}/messages")]
    public Task<ChatMessage[]> History(
        Guid id,
        [FromQuery] int offset = 0,
        [FromQuery] string? search = null
    ) => messenger.History(id, Me, offset, search);

    [HttpGet("chats/{id:guid}/messages/page")]
    public Task<MessagePage> Timeline(Guid id, [FromQuery] Guid? before, [FromQuery] Guid? after, [FromQuery] Guid? around) =>
        messenger.Timeline(id, Me, before, after, around);

    [HttpPost("chats/{id:guid}/messages/snapshot")]
    public Task<ChatMessage[]> MessageSnapshot(Guid id, MessageSnapshotRequest request) =>
        messenger.MessageSnapshot(id, Me, request.MessageIds);

    public sealed record MessageSnapshotRequest(
        [System.ComponentModel.DataAnnotations.Required, System.ComponentModel.DataAnnotations.MaxLength(200)]
        Guid[] MessageIds);

    [HttpGet("chats/{id:guid}/messages/{messageId:guid}/offset")]
    public Task<int> MessageOffset(Guid id, Guid messageId) => messenger.MessageOffset(id, Me, messageId);

    [HttpPost("chats/{id:guid}/messages")]
    public async Task<object> Send(Guid id, SendMessageRequest r) =>
        new { id = await messenger.Send(id, Me, r) };

    [HttpPatch("messages/{id:guid}")]
    public async Task<IActionResult> Edit(Guid id, SendMessageRequest r)
    {
        var (m, chatId) = await VisibleMessage(id);
        await access.Chat(chatId, Me, true);
        if (m.SenderId != Me)
            throw new ApiException(403, "Можно редактировать свои сообщения.");
        if (r.Text.Trim().Length is < 1 or > 2000)
            throw new ApiException(400, "Текст: 1–2000 символов.");
        m.Text = r.Text.Trim();
        m.EditedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await messenger.NotifyChat(chatId, "message", new { changedIds = new[] { id } });
        return NoContent();
    }

    [HttpDelete("messages/{id:guid}")]
    public async Task<IActionResult> DeleteMessage(Guid id)
    {
        var (m, chatId) = await VisibleMessage(id);
        await DeleteMessages(chatId, [m]);
        return NoContent();
    }

    [HttpPost("chats/{id:guid}/messages/delete")]
    public async Task<IActionResult> DeleteSelectedMessages(Guid id, DeleteMessagesRequest request)
    {
        await access.Chat(id, Me);
        var ids = request.MessageIds.Distinct().ToArray();
        var messages = await db.Messages.Where(message =>
            message.ChatId == id && ids.Contains(message.Id) && !message.IsSystem)
            .ToArrayAsync();
        if (ids.Length != messages.Length)
            throw new ApiException(404, "Сообщение не найдено.");
        await DeleteMessages(id, messages);
        return NoContent();
    }

    private async Task DeleteMessages(Guid chatId, MessageEntity[] messages)
    {
        if (messages.Any(message => message.SenderId != Me) &&
            !await access.CanModerateMessages(chatId, Me))
            throw new ApiException(403, "Недостаточно прав для удаления сообщений.");
        var deleted = DateTime.UtcNow;
        foreach (var message in messages)
            message.DeletedAtUtc ??= deleted;
        await db.SaveChangesAsync();
        await messenger.NotifyChat(chatId, "message", new { deletedIds = messages.Select(message => message.Id) });
    }

    [HttpPost("chats/{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id)
    {
        await access.Chat(id, Me);
        var mids = await db
            .Messages.Where(x =>
                x.ChatId == id
                && x.SenderId != Me && x.DeletedAtUtc == null
                && !db.MessageReceipts.Any(r => r.MessageId == x.Id && r.UserId == Me)
            )
            .Select(x => x.Id)
            .ToArrayAsync();
        foreach (var mid in mids)
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT OR IGNORE INTO MessageReceipts (MessageId,UserId,ReadAtUtc) VALUES ({mid},{Me},{DateTime.UtcNow})"
            );
        if (mids.Length > 0)
            await messenger.NotifyChat(id, "read");
        return NoContent();
    }

    [HttpPost("chats/{id:guid}/files"), RequestSizeLimit(104857600)]
    public async Task<FileInfoDto> Upload(Guid id, IFormFile file, [FromForm] string? kind)
    {
        await messenger.RequireTextChat(id);
        await access.Chat(id, Me, true);
        var policy = await access.Policy();
        if (file.Length == 0 || file.Length > policy.MaxUploadMb * 1024L * 1024)
            throw new ApiException(400, $"Размер файла: до {policy.MaxUploadMb} МБ.");
        var dir = configuration["Storage:Directory"] ?? Path.Combine(env.ContentRootPath, "storage");
        Directory.CreateDirectory(dir);
        var attachmentKind = ClassifyAttachment(file, kind);
        var key = Guid.NewGuid().ToString("N");
        // Stage outside the GUID namespace: cleanup never sees an in-progress upload.
        var staged = Path.Combine(dir, key + ".upload");
        try
        {
            await using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await file.CopyToAsync(output, HttpContext.RequestAborted);
            using var storageLease = await StorageMutationGate.Enter(HttpContext.RequestAborted);
            if (objects?.Enabled == true && await objects.WritesRemote(db, HttpContext.RequestAborted))
            {
                await using var input = System.IO.File.OpenRead(staged);
                await objects.PutAttachment(key, input, HttpContext.RequestAborted);
            }
            else
                System.IO.File.Move(staged, Path.Combine(dir, key));
            var entity = new AttachmentEntity
            {
                Id = Guid.NewGuid(),
                ChatId = id,
                UploadedBy = Me,
                Name = Path.GetFileName(file.FileName),
                ContentType = file.ContentType,
                Kind = attachmentKind,
                StorageKey = key,
                Size = file.Length,
            };
            db.Attachments.Add(entity);
            await db.SaveChangesAsync();
            return MessengerService.FileDto(entity);
        }
        finally
        {
            try { System.IO.File.Delete(staged); }
            catch (IOException) { logger.LogWarning("Could not remove temporary upload."); }
            catch (UnauthorizedAccessException) { logger.LogWarning("Could not remove temporary upload."); }
        }
    }

    [HttpGet("files/{id:guid}")]
    public async Task<IActionResult> Download(Guid id)
    {
        var f = await db.Attachments.FindAsync(id);
        if (f is null)
        {
            logger.LogDebug("Attachment {AttachmentId} has no database record", id);
            throw new ApiException(404, "Файл не найден.");
        }
        try
        {
            await access.Chat(f.ChatId, Me);
            if (f.MessageId == null && f.UploadedBy != Me)
                throw new ApiException(403, "Файл ещё не отправлен.");
        }
        catch (ApiException)
        {
            logger.LogDebug("Access check rejected attachment {AttachmentId} in chat {ChatId}", id, f.ChatId);
            throw;
        }
        var directory = configuration["Storage:Directory"] ?? Path.Combine(env.ContentRootPath, "storage");
        var file = new FileInfo(Path.Combine(directory, f.StorageKey));
        if (objects?.Enabled == true)
        {
            // Keep an open handle to the local copy while migration can unlink it.
            try
            {
                var local = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    65536, useAsync: true);
                Response.Headers.CacheControl = "private, no-cache";
                return File(local, "application/octet-stream", f.Name);
            }
            catch (IOException failure) when (failure is FileNotFoundException or DirectoryNotFoundException) { }

            var response = await objects.OpenAttachment(f.StorageKey, HttpContext.RequestAborted);
            if (response is not null)
            {
                HttpContext.Response.RegisterForDispose(response);
                if (response.ContentLength != f.Size)
                    logger.LogWarning("S3 attachment {AttachmentId} has {ActualBytes} bytes instead of {ExpectedBytes}",
                        id, response.ContentLength, f.Size);
                Response.Headers.CacheControl = "private, no-cache";
                return File(response.ResponseStream, "application/octet-stream", f.Name);
            }
        }
        if (!file.Exists)
        {
            logger.LogWarning("Attachment {AttachmentId} ({Kind}) in chat {ChatId} is missing from storage", id, f.Kind, f.ChatId);
            throw new ApiException(404, "Файл не найден.");
        }
        if (file.Length != f.Size)
            logger.LogWarning("Attachment {AttachmentId} size differs from metadata: {ActualBytes} bytes instead of {ExpectedBytes}",
                id, file.Length, f.Size);

        Response.Headers.CacheControl = "private, no-cache";
        return new PhysicalFileResult(file.FullName, "application/octet-stream")
        {
            FileDownloadName = f.Name,
            EntityTag = new EntityTagHeaderValue($"\"{f.Id:N}-{file.Length:x}-{file.LastWriteTimeUtc.Ticks:x}\"")
        };
    }

    [HttpPatch("chats/{id:guid}/details")]
    public async Task<IActionResult> UpdateChatDetails(Guid id, ChatDetailsRequest request)
    {
        var chat = await access.ManageChat(id, Me);
        if (chat.Type == "direct")
            return BadRequest(new { error = "У личного чата нет описания." });
        SetChatDetails(chat, request);
        await db.SaveChangesAsync();
        await messenger.NotifyChat(id, "chats");
        return NoContent();
    }

    private static void SetChatDetails(ChatEntity chat, ChatDetailsRequest request)
    {
        chat.Description = request.Description.Trim();
        chat.Icon = request.Icon.Trim();
        chat.Category = chat.SpaceId.HasValue ? request.Category.Trim() : "";
    }

    [HttpGet("chats/{id:guid}/pins")]
    public async Task<ChatMessage[]> Pins(Guid id)
    {
        await access.Chat(id, Me);
        await messenger.RequireTextChat(id);
        var ids = await db.Messages.Where(m => m.ChatId == id && m.PinnedAtUtc != null && m.DeletedAtUtc == null)
            .OrderByDescending(m => m.PinnedAtUtc).Select(m => m.Id).ToArrayAsync();
        return await messenger.ReadMessages(ids, Me);
    }

    [HttpPut("messages/{id:guid}/pin")]
    public Task<IActionResult> Pin(Guid id) => ChangePin(id, true);

    [HttpDelete("messages/{id:guid}/pin")]
    public Task<IActionResult> Unpin(Guid id) => ChangePin(id, false);

    [HttpPost("chats/{id:guid}/messages/pin")]
    public async Task<PinMessagesResult> PinSelectedMessages(Guid id, PinMessagesRequest request)
    {
        await RequirePinAccess(id);
        var ids = request.MessageIds.Distinct().ToArray();
        var messages = await db.Messages.Where(message =>
            message.ChatId == id && ids.Contains(message.Id) && message.DeletedAtUtc == null && !message.IsSystem)
            .ToArrayAsync();
        if (ids.Length != messages.Length)
            throw new ApiException(404, "Сообщение не найдено.");
        return await SetPinned(id, messages, request.Pin);
    }

    private async Task<IActionResult> ChangePin(Guid id, bool pin)
    {
        var (message, chatId) = await VisibleMessage(id);
        await RequirePinAccess(chatId);
        await SetPinned(chatId, [message], pin);
        return NoContent();
    }

    private async Task RequirePinAccess(Guid chatId)
    {
        await access.Chat(chatId, Me, write: true);
        await messenger.RequireTextChat(chatId);
        var chat = await db.Chats.SingleAsync(c => c.Id == chatId);
        if (chat.Type != "direct")
            await access.ManageChat(chatId, Me);
    }

    private async Task<PinMessagesResult> SetPinned(Guid chatId, MessageEntity[] messages, bool pin)
    {
        DateTime? pinnedAtUtc = pin ? DateTime.UtcNow : null;
        var changed = messages.Where(message => message.PinnedAtUtc.HasValue != pin).ToArray();
        var result = new PinMessagesResult(changed.Select(message => message.Id).ToArray(), pinnedAtUtc);
        if (changed.Length == 0)
            return result;

        foreach (var message in changed)
            message.PinnedAtUtc = pinnedAtUtc;
        if (pin)
            await messenger.AddSystemMessage(chatId, Me, changed.Length == 1
                ? "закрепил(а) сообщение."
                : "закрепил(а) несколько сообщений.");
        await db.SaveChangesAsync();
        await messenger.NotifyChat(chatId, "message", result);
        return result;
    }

    [HttpPost("messages/{id:guid}/forward")]
    public async Task<IActionResult> Forward(Guid id, ForwardMessageRequest request)
    {
        var (source, _) = await VisibleMessage(id);
        var forwarded = await messenger.Forward(source, request.ChatId, Me, request.ClientOperationId);
        return Ok(new { id = forwarded });
    }

    private async Task<(MessageEntity Message, Guid ChatId)> VisibleMessage(Guid id)
    {
        var message = await db.Messages.SingleOrDefaultAsync(m =>
            m.Id == id && m.DeletedAtUtc == null && !m.IsSystem)
            ?? throw new ApiException(404, "Сообщение не найдено.");
        if (message.ChatId is not { } chatId)
            throw new ApiException(404, "Сообщение не найдено.");
        await access.Chat(chatId, Me);
        return (message, chatId);
    }

    [HttpGet("messages/search")]
    public Task<ChatMessage[]> SearchMessages([FromQuery] MessageSearch request) => messenger.Search(Me, request);

    [HttpGet("messages/search/page")]
    public Task<MessagePage> SearchPage([FromQuery] MessageSearch request, [FromQuery] Guid? cursor) =>
        messenger.SearchPage(Me, request, cursor);

    [HttpGet("chats/{id:guid}/pins/page")]
    public Task<MessagePage> PinPage(Guid id, [FromQuery] int offset = 0) => messenger.PinPage(id, Me, offset);


    private static string DisplayName(UserEntity user) =>
        string.IsNullOrEmpty(user.DisplayName) ? user.UserName ?? "" : user.DisplayName;

    private static string ClassifyAttachment(IFormFile file, string? requested)
    {
        if (requested == "file")
            return "file";
        var mime = file.ContentType.Split(';', 2)[0].ToLowerInvariant();
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var genericMime = mime is "" or "application/octet-stream";
        if (mime is "image/png" or "image/jpeg" or "image/webp" or "image/gif" or "image/avif")
            return "image";
        if (requested == "image")
            throw new ApiException(400, "Этот формат изображения не поддерживается.");
        if (mime is "video/mp4" or "video/webm") return "video";
        if (requested == "music" && mime is ("audio/mp4" or "audio/webm" or "audio/ogg" or "audio/flac" or "audio/wav" or "audio/aac"))
            return "music";
        if (mime is "audio/mpeg" or "audio/mp3" || genericMime && extension == ".mp3")
            return "music";
        var knownAudio = mime.StartsWith("audio/") ||
            genericMime && extension is ".m4a" or ".opus" or ".ogg" or ".wav" or ".flac";
        if (knownAudio && (requested == "voice" || mime == "audio/webm" || extension is ".m4a" or ".opus"))
            return "voice";
        if (requested == "voice")
            throw new ApiException(400, "Этот формат вложения не поддерживается.");
        return "file";
    }

    internal static string ValidName(string name) =>
        name.Trim().Length is > 0 and <= 100
            ? name.Trim()
            : throw new ApiException(400, "Название: 1–100 символов.");
}
