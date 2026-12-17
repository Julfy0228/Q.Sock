using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Q.Sock.Server.Data;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed partial class MessengerService(
    ChatDbContext db,
    AccessService access,
    IHubContext<ChatHub> hub,
    UserPresence presence,
    S3AttachmentStorage? objects = null
) : IPluginMessenger
{
    Task IPluginMessenger.NotifySpaceMembershipChanged(Guid spaceId, Guid[] affectedUsers) =>
        NotifySpaceMembershipChanged(spaceId, affectedUsers);

    Task IPluginMessenger.NotifyMessage(Guid chatId, NewChatMessageInfo message) =>
        NotifyChat(chatId, "message", message);

    public Task NotifySections(Guid spaceId) => NotifySpace(spaceId, "sections");

    public Task NotifySpaceRoles(Guid spaceId) => NotifySpace(spaceId, "space-roles");

    public Task NotifySpaceDeleted(Guid spaceId, Guid[] memberIds) =>
        NotifySessions(db.Users.Where(user => memberIds.Contains(user.Id)).Select(user => user.Id),
            "Changed", new { kind = "space-deleted", spaceId });

    public Task NotifySpaceMembershipChanged(Guid spaceId, Guid affectedUser) =>
        NotifySpaceMembershipChanged(spaceId, [affectedUser]);

    internal Task NotifySpaceMembershipChanged(Guid spaceId, Guid[] affectedUsers) =>
        NotifySessions(db.SpaceMembers.Where(member => member.SpaceId == spaceId && (member.Active || affectedUsers.Contains(member.UserId)))
            .Select(member => member.UserId), "Changed", new { kind = "space-members", spaceId });

    private Task NotifySpace(Guid spaceId, string kind) =>
        NotifySessions(db.SpaceMembers.Where(member => member.SpaceId == spaceId && member.Active).Select(member => member.UserId),
            "Changed", new { kind, spaceId });

    public Task NotifyChat(Guid chatId, string kind, object? value = null) =>
        NotifySessions(ChatMembers(chatId).Select(member => member.UserId), "Changed", new { kind, chatId, value });

    public Task NotifyChatDeleted(Guid chatId, Guid[] memberIds) =>
        NotifySessions(db.Users.Where(user => memberIds.Contains(user.Id)).Select(user => user.Id),
            "Changed", new { kind = "chat-deleted", chatId });

    public Task NotifyCustomStatus(Guid userId)
    {
        var recipients = db.ChatParticipants.Where(other =>
                other.Active && db.ChatParticipants.Any(member =>
                    member.ChatId == other.ChatId && member.UserId == userId && member.Active))
            .Select(other => other.UserId).Union(db.Users.Where(user => user.Id == userId).Select(user => user.Id));
        return NotifySessions(recipients, "Changed", new { kind = "custom-status", userId });
    }

    public Task NotifyPresence(PresenceChangedInfo change)
    {
        var recipients = db.ChatParticipants.Where(other =>
                other.Active && other.UserId != change.UserId
                && db.ChatParticipants.Any(member =>
                    member.ChatId == other.ChatId && member.UserId == change.UserId && member.Active))
            .Select(other => other.UserId);

        return NotifySessions(recipients, "PresenceChanged", change);
    }

    public async Task Typing(Guid chatId, Guid userId)
    {
        await access.Chat(chatId, userId, write: true);
        await RequireTextChat(chatId);
        if (!presence.TryPublishTyping(userId))
            return;

        var recipients = ChatMembers(chatId).Where(member => member.UserId != userId).Select(member => member.UserId);
        await NotifySessions(recipients, "ChatTyping", new ChatTypingInfo(chatId, userId, DateTime.UtcNow.AddSeconds(5)));
    }

    private IQueryable<ChatParticipantEntity> ChatMembers(Guid chatId) =>
        db.ChatParticipants.Where(member => member.ChatId == chatId && member.Active);

    private async Task NotifySessions<T>(IQueryable<Guid> recipients, string name, T payload)
    {
        var now = DateTime.UtcNow;
        var sessions = await db.DeviceSessions.Where(session =>
                session.RevokedAtUtc == null && session.ExpiresAtUtc > now
                && recipients.Contains(session.UserId)
                && db.Users.Any(user => user.Id == session.UserId && !user.IsSuspended))
            .Select(session => session.Id)
            .ToArrayAsync();

        if (sessions.Length > 0)
            await hub.Clients.Groups(sessions.Select(ChatHub.SessionGroup).ToArray()).SendAsync(name, payload);
    }

    public async Task RequireTextChat(Guid chatId)
    {
        if (await db.Chats.AnyAsync(chat => chat.Id == chatId && chat.Type == "room"))
            throw new ApiException(400, "Для сообщений выберите текстовый канал.");
    }

    public async Task<int> MessageOffset(Guid chatId, Guid userId, Guid messageId)
    {
        await access.Chat(chatId, userId);
        await RequireTextChat(chatId);
        var target = await db.Messages.AsNoTracking().Where(message =>
            message.ChatId == chatId && message.Id == messageId && message.DeletedAtUtc == null)
            .Select(message => new { message.SentAt, message.Id }).SingleOrDefaultAsync()
            ?? throw new ApiException(404, "Сообщение удалено.");
        return await db.Database.SqlQuery<int>($"""
            SELECT count(*) AS "Value" FROM "Messages"
            WHERE "ChatId" = {chatId} AND "DeletedAtUtc" IS NULL
              AND (julianday("SentAt") > julianday({target.SentAt})
                OR (julianday("SentAt") = julianday({target.SentAt}) AND "Id" > {target.Id}))
            """).SingleAsync();
    }

    public async Task<ChatMessage[]> History(
        Guid chatId,
        Guid userId,
        int offset = 0,
        string? search = null
    )
    {
        await access.Chat(chatId, userId);
        await RequireTextChat(chatId);
        var skip = Math.Max(offset, 0);
        var filter = string.IsNullOrWhiteSpace(search) ? "" : search.Trim();
        ((SqliteConnection)db.Database.GetDbConnection()).CreateFunction<string, string, bool>(
            "qsock_contains", (text, query) => text.Contains(query, StringComparison.OrdinalIgnoreCase),
            isDeterministic: true);
        var page = await db
            .Messages.FromSqlInterpolated(
                $"""
                SELECT * FROM "Messages"
                WHERE "ChatId" = {chatId} AND "DeletedAtUtc" IS NULL
                    AND ({filter} = '' OR qsock_contains("Text", {filter}))
                ORDER BY julianday("SentAt") DESC, "Id" DESC
                LIMIT 100 OFFSET {skip}
                """
            )
            .AsNoTracking()
            .Select(message => message.Id)
            .ToArrayAsync();
        return await ReadMessages(page.Reverse().ToArray(), userId);
    }

    internal async Task<ChatMessage[]> ReadMessages(Guid[] page, Guid userId)
    {
        var storedMessages = await db
            .Messages.AsNoTracking()
            .Where(x => page.Contains(x.Id) && x.DeletedAtUtc == null)
            .Join(
                db.Users,
                x => x.SenderId,
                u => u.Id,
                (x, u) =>
                    new { x.BodyVersion, Message = new ChatMessage
                    {
                        Id = x.Id,
                        ClientOperationId = x.SenderId == userId ? x.ClientOperationId : null,
                        ChatId = x.ChatId!.Value,
                        IsSystem = x.IsSystem,
                        PinnedAtUtc = x.PinnedAtUtc,
                        ForwardedFrom = x.ForwardedFrom,
                        ReplyTo = x.ReplyToMessageId.HasValue
                            ? new MessageReplyInfo(x.ReplyToMessageId.Value, null, null)
                            : null,
                        SenderId = x.SenderId,
                        SenderName = u.DisplayName == "" ? u.UserName! : u.DisplayName,
                        AvatarVersion = u.AvatarVersion,
                        Text = x.Text,
                        SentAtUtc = x.SentAt.UtcDateTime,
                        EditedAtUtc = x.EditedAtUtc,
                    } }
            )
            .ToArrayAsync();
        if (objects?.Enabled == true)
            await Parallel.ForEachAsync(storedMessages.Where(row => row.BodyVersion.HasValue),
                new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (row, cancellation) =>
                {
                    row.Message.Text = await MessageBody(row.Message.Id, row.BodyVersion, row.Message.Text, cancellation);
                });
        var messages = storedMessages.Select(row => row.Message).ToArray();
        var files = await db
            .Attachments.AsNoTracking()
            .Where(x => x.MessageId != null && page.Contains(x.MessageId.Value))
            .ToArrayAsync();
        var receipts = await db
            .MessageReceipts.Where(x => page.Contains(x.MessageId))
            .GroupBy(x => x.MessageId)
            .Select(x => new { Id = x.Key, Count = x.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count);
        var replyIds = messages.Where(message => message.ReplyTo is not null)
            .Select(message => message.ReplyTo!.Id).Distinct().ToArray();
        var replies = await ReplyPreviews(replyIds);
        var chatIds = messages.Select(m => m.ChatId).Distinct().ToArray();
        var spaces = await db.Chats.Where(c => chatIds.Contains(c.Id) && c.SpaceId.HasValue)
            .ToDictionaryAsync(c => c.Id, c => c.SpaceId!.Value);
        var colors = new Dictionary<(Guid Space, Guid User), string?>();
        foreach (var space in spaces.Values.Distinct())
            foreach (var group in (await SpaceRolesControllerData.Assigned(db, space)).GroupBy(row => row.UserId))
                colors[(space, group.Key)] = HighestRoleColor(group.Select(row => row.Role));
        foreach (var m in messages)
        {
            m.Attachments = files.Where(x => x.MessageId == m.Id).Select(FileDto).ToArray();
            m.ReadCount = receipts.GetValueOrDefault(m.Id);
            if (m.ReplyTo is { } reply && replies.TryGetValue((m.ChatId, reply.Id), out var preview))
                m.ReplyTo = preview;
            if (spaces.TryGetValue(m.ChatId, out var space))
                m.SenderRoleColor = colors.GetValueOrDefault((space, m.SenderId));
        }
        var byId = messages.ToDictionary(message => message.Id);
        return page.Where(byId.ContainsKey).Select(id => byId[id]).ToArray();
    }

    private async Task<Dictionary<(Guid, Guid), MessageReplyInfo>> ReplyPreviews(Guid[] ids)
    {
        if (ids.Length == 0)
            return [];
        var targets = await db.Messages.AsNoTracking()
            .Where(message => ids.Contains(message.Id) && message.ChatId != null &&
                message.DeletedAtUtc == null && !message.IsSystem)
            .Join(db.Users, message => message.SenderId, user => user.Id,
                (message, user) => new
                {
                    ChatId = message.ChatId!.Value,
                    message.Id,
                    Name = user.DisplayName == "" ? user.UserName : user.DisplayName,
                    Preview = message.Text.Length <= 200 ? message.Text : message.Text.Substring(0, 200) + "…",
                })
            .ToArrayAsync();
        return targets.ToDictionary(item => (item.ChatId, item.Id),
            item => new MessageReplyInfo(item.Id, item.Name, item.Preview == "" ? "Вложение" : item.Preview));
    }

    private async Task<string> MessageBody(Guid id, Guid? version, string text, CancellationToken cancellation = default)
    {
        if (objects?.Enabled != true || version is not { } key) return text;
        return await objects.ReadMessage(id, key, cancellation)
            ?? throw new ApiException(503, "Текст сообщения отсутствует в объектном хранилище.");
    }

    internal async Task SetMessageBody(MessageEntity message, string text, CancellationToken cancellation = default)
    {
        message.BodyVersion = objects?.StoreMessageBodies == true && text.Length > 0
            ? await objects.PutMessage(message.Id, text, cancellation) : null;
        message.Text = text;
    }

    public async Task<Guid> Send(Guid chatId, Guid userId, SendMessageRequest r)
    {
        await access.Chat(chatId, userId, true);
        await RequireTextChat(chatId);
        var text = r.Text.Trim();
        if (
            text.Length > 2000
            || (text.Length == 0 && r.AttachmentIds.Length == 0)
            || r.AttachmentIds.Length > 10
            || r.ClientOperationId == Guid.Empty
        )
            throw new ApiException(
                400,
                "Сообщение: до 2000 символов, до 10 файлов, обязателен идентификатор операции."
            );
        var duplicate = await db.Messages.SingleOrDefaultAsync(x =>
            x.SenderId == userId && x.ClientOperationId == r.ClientOperationId
        );
        if (duplicate != null)
        {
            if (duplicate.ChatId != chatId)
                throw new ApiException(409, "Операция уже использована в другом чате.");
            return duplicate.Id;
        }
        MessageReplyInfo? reply = null;
        if (r.ReplyToMessageId is { } replyId)
        {
            var previews = await ReplyPreviews([replyId]);
            if (!previews.TryGetValue((chatId, replyId), out reply))
                throw new ApiException(404, "Сообщение для ответа недоступно.");
        }
        var ids = r.AttachmentIds.Distinct().ToArray();
        var files = await db
            .Attachments.Where(x =>
                ids.Contains(x.Id)
                && x.ChatId == chatId
                && x.UploadedBy == userId
                && x.MessageId == null
            )
            .ToArrayAsync();
        if (files.Length != ids.Length)
            throw new ApiException(400, "Файл не найден или уже прикреплён.");
        var m = new MessageEntity
        {
            Id = Guid.NewGuid(),
            ChatId = chatId,
            SenderId = userId,
            Text = text,
            SentAt = DateTimeOffset.UtcNow,
            ClientOperationId = r.ClientOperationId,
            ReplyToMessageId = r.ReplyToMessageId,
        };
        await SetMessageBody(m, text);
        db.Messages.Add(m);
        foreach (var file in files)
            file.MessageId = m.Id;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var existing = await db.Messages.SingleOrDefaultAsync(x =>
                x.SenderId == userId && x.ClientOperationId == r.ClientOperationId
            );
            if (existing == null || existing.ChatId != chatId)
                throw;
            return existing.Id;
        }
        await NotifyNewMessage(chatId, m, files, reply);
        return m.Id;
    }

    private async Task NotifyNewMessage(
        Guid chatId, MessageEntity stored, IEnumerable<AttachmentEntity> attachments, MessageReplyInfo? reply = null)
    {
        var chat = await db.Chats.AsNoTracking().SingleAsync(item => item.Id == chatId);
        var author = await db.Users.AsNoTracking().SingleAsync(user => user.Id == stored.SenderId);
        var sender = string.IsNullOrWhiteSpace(author.DisplayName) ? author.UserName ?? "" : author.DisplayName;
        var senderRoleColor = chat.SpaceId is { } space
            ? HighestRoleColor((await SpaceRolesControllerData.Assigned(db, space, stored.SenderId)).Select(row => row.Role))
            : null;
        var message = new ChatMessage
        {
            Id = stored.Id,
            ChatId = chatId,
            SenderId = stored.SenderId,
            SenderName = sender,
            SenderRoleColor = senderRoleColor,
            AvatarVersion = author.AvatarVersion,
            Text = stored.Text,
            ReplyTo = reply,
            ForwardedFrom = stored.ForwardedFrom,
            SentAtUtc = stored.SentAt.UtcDateTime,
            Attachments = attachments.Select(FileDto).ToArray(),
        };
        var preview = stored.Text.Length == 0 ? "Вложение" : stored.Text[..Math.Min(stored.Text.Length, 150)];
        var notification = new NewChatMessageInfo(
            stored.Id, stored.SenderId, sender, chat.SpaceId, chat.Type == "direct" ? sender : chat.Name, preview, message);
        var recipients = ChatMembers(chatId).Select(member => member.UserId);
        if (chat.Type == "direct")
        {
            await NotifyChat(chatId, "message", notification);
            return;
        }

        var mentions = MentionPattern.Matches(stored.Text).Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (mentions.Count == 0)
        {
            await NotifyChat(chatId, "message", notification);
            return;
        }

        var mentionAll = mentions.Remove("all");
        var names = mentions.Select(mention => mention.ToUpperInvariant()).ToArray();
        var direct = db.Users.Where(user => user.NormalizedUserName != null && names.Contains(user.NormalizedUserName))
            .Select(user => user.Id);
        var roleMembers = recipients.Where(_ => false);
        if (chat.SpaceId is { } spaceId)
        {
            var roles = await db.SpaceRoles.AsNoTracking().Where(role => role.SpaceId == spaceId).ToArrayAsync();
            var ids = roles.Where(role => mentions.Contains("role-" + role.Id.ToString("N"))
                    || (role.MentionId is not null && mentions.Contains(role.MentionId)))
                .Select(role => role.Id).ToArray();
            if (ids.Length > 0)
                roleMembers = db.SpaceRoleAssignments.Where(role => role.SpaceId == spaceId && ids.Contains(role.RoleId))
                    .Select(role => role.UserId);
        }

        await NotifySessions(recipients.Where(id => direct.Contains(id)), "Changed",
            new { kind = "message", chatId, value = notification, mention = "direct" });
        if (mentionAll)
        {
            await NotifySessions(recipients.Where(id => !direct.Contains(id)), "Changed",
                new { kind = "message", chatId, value = notification, mention = "all" });
            return;
        }
        await NotifySessions(recipients.Where(id => !direct.Contains(id) && roleMembers.Contains(id)), "Changed",
            new { kind = "message", chatId, value = notification, mention = "role" });
        await NotifySessions(recipients.Where(id => !direct.Contains(id) && !roleMembers.Contains(id)), "Changed",
            new { kind = "message", chatId, value = notification });
    }

    private static readonly Regex MentionPattern = new(@"(?<![\p{L}\p{N}_@])@([\p{L}\p{N}_-]+)", RegexOptions.Compiled);

    public async Task<ChatMessage[]> Search(Guid userId, MessageSearch request) =>
        (await SearchMessages(userId, request, null, false)).Items;

    public Task<MessagePage> SearchPage(Guid userId, MessageSearch request, Guid? cursor) =>
        SearchMessages(userId, request, cursor, true);

    private async Task<MessagePage> SearchMessages(Guid userId, MessageSearch request, Guid? cursor, bool paginated)
    {
        await access.User(userId);
        if (request.ChatId is { } chatId)
        {
            await access.Chat(chatId, userId);
            await RequireTextChat(chatId);
        }

        var text = request.Text?.Trim() ?? "";
        var mention = request.Mention?.Trim().TrimStart('@') ?? "";
        var kind = request.Has ?? "";
        if (kind is not ("" or "link" or "file" or "image" or "voice" or "music" or "pinned"))
            throw new ApiException(400, "Неизвестный тип вложения.");
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        connection.CreateFunction<string, string, bool>("qsock_contains",
            (value, query) => value.Contains(query, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
        connection.CreateFunction<string, string, bool>("qsock_mentions", ContainsMention, isDeterministic: true);
        var marker = cursor is { } id ? await FindMessageCursor(id, userId, request.ChatId) : null;
        var time = marker?.Time;
        var markerId = marker?.Id;
        var limit = paginated ? PageSize + 1 : 100;
        var offset = paginated ? 0 : Math.Max(0, request.Offset);
        var page = await db.Database.SqlQuery<Guid>($"""
            SELECT m."Id" AS "Value" FROM "Messages" m
            JOIN "Chats" c ON c."Id" = m."ChatId"
            JOIN "ChatParticipants" p ON p."ChatId" = c."Id" AND p."UserId" = {userId} AND p."Active" = 1
            WHERE m."DeletedAtUtc" IS NULL AND m."IsSystem" = 0 AND c."Type" <> 'room'
              AND ({time} IS NULL OR
                ({request.Oldest} AND julianday(m."SentAt") > {time}) OR
                (NOT {request.Oldest} AND julianday(m."SentAt") < {time}) OR
                (julianday(m."SentAt") = {time} AND m."Id" < {markerId}))
              AND ({request.ChatId} IS NULL OR c."Id" = {request.ChatId})
              AND ({request.SpaceId} IS NULL OR c."SpaceId" = {request.SpaceId})
              AND ({request.AuthorId} IS NULL OR m."SenderId" = {request.AuthorId})
              AND ({request.After} IS NULL OR julianday(m."SentAt") >= julianday({request.After}))
              AND ({request.Before} IS NULL OR julianday(m."SentAt") < julianday({request.Before}))
              AND ({text} = '' OR qsock_contains(m."Text", {text}))
              AND ({mention} = '' OR qsock_mentions(m."Text", {mention}))
              AND ({kind} = ''
                OR ({kind} = 'pinned' AND m."PinnedAtUtc" IS NOT NULL)
                OR ({kind} = 'link' AND (instr(m."Text", 'https://') > 0 OR instr(m."Text", 'http://') > 0))
                OR EXISTS (SELECT 1 FROM "Attachments" a WHERE a."MessageId" = m."Id"
                    AND ({kind} = 'file' OR a."Kind" = {kind})))
            ORDER BY CASE WHEN {request.Oldest} THEN julianday(m."SentAt") END ASC,
                julianday(m."SentAt") DESC, m."Id" DESC
            LIMIT {limit} OFFSET {offset}
            """).ToArrayAsync();
        var ids = paginated ? page.Take(PageSize).ToArray() : page;
        return new(await ReadMessages(ids, userId), null,
            paginated && page.Length > PageSize ? ids[^1] : null);
    }

    private static bool ContainsMention(string text, string name)
    {
        var token = "@" + name;
        var start = 0;
        while (start < text.Length)
        {
            var index = text.IndexOf(token, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                return false;
            var end = index + token.Length;
            if ((index == 0 || !char.IsLetterOrDigit(text[index - 1])) &&
                (end == text.Length || !char.IsLetterOrDigit(text[end])))
                return true;
            start = end;
        }
        return false;
    }

    public async Task AddSystemMessage(Guid chatId, Guid actorId, string action)
    {
        if (!await db.Chats.AnyAsync(chat => chat.Id == chatId && chat.Type != "room"))
            return;
        var actor = await db.Users.Where(user => user.Id == actorId)
            .Select(user => user.DisplayName == "" ? user.UserName : user.DisplayName).SingleAsync();
        db.Messages.Add(new MessageEntity
        {
            Id = Guid.NewGuid(), SenderId = actorId, ChatId = chatId, SentAt = DateTimeOffset.UtcNow,
            IsSystem = true, Text = actor + " " + action,
        });
    }

    public async Task<Guid> Forward(MessageEntity source, Guid chatId, Guid userId, Guid operation)
    {
        await access.Chat(chatId, userId, write: true);
        await RequireTextChat(chatId);
        if (operation == Guid.Empty)
            throw new ApiException(400, "Укажите идентификатор операции.");
        var duplicate = await db.Messages.AsNoTracking().SingleOrDefaultAsync(x =>
            x.SenderId == userId && x.ClientOperationId == operation);
        if (duplicate != null)
            return ExistingForward(duplicate, chatId);
        var author = await db.Users.Where(u => u.Id == source.SenderId)
            .Select(u => u.DisplayName == "" ? u.UserName : u.DisplayName).SingleAsync();
        var message = new MessageEntity
        {
            Id = Guid.NewGuid(), ChatId = chatId, SenderId = userId, Text = await MessageBody(source.Id, source.BodyVersion, source.Text),
            SentAt = DateTimeOffset.UtcNow, ClientOperationId = operation,
            ForwardedFrom = source.ForwardedFrom ?? author,
        };
        await SetMessageBody(message, message.Text);
        using var storageLease = await StorageMutationGate.Enter();
        var attachments = await db.Attachments.AsNoTracking().Where(a => a.MessageId == source.Id).ToArrayAsync();
        db.Messages.Add(message);
        var copies = attachments.Select(a => new AttachmentEntity
        {
            Id = Guid.NewGuid(), ChatId = chatId, MessageId = message.Id, UploadedBy = userId,
            Name = a.Name, ContentType = a.ContentType, StorageKey = a.StorageKey, Size = a.Size, Kind = a.Kind,
        }).ToArray();
        db.Attachments.AddRange(copies);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var existing = await db.Messages.AsNoTracking().SingleOrDefaultAsync(x =>
                x.SenderId == userId && x.ClientOperationId == operation);
            if (existing == null)
                throw;
            return ExistingForward(existing, chatId);
        }
        storageLease.Dispose();
        await NotifyNewMessage(chatId, message, copies);
        return message.Id;
    }

    private static Guid ExistingForward(MessageEntity message, Guid chatId) =>
        message.ChatId == chatId ? message.Id : throw new ApiException(409, "Операция уже использована в другом чате.");


    private static string? HighestRoleColor(IEnumerable<SpaceRoleInfo> roles) =>
        SpaceRolesControllerData.InPriorityOrder(roles).FirstOrDefault(role => !string.IsNullOrWhiteSpace(role.Color))?.Color;

    public static FileInfoDto FileDto(AttachmentEntity x) =>
        new()
        {
            Id = x.Id,
            Name = x.Name,
            ContentType = x.ContentType,
            Kind = x.Kind,
            Size = x.Size,
        };
}
