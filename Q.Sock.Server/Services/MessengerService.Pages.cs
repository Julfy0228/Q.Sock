using Microsoft.EntityFrameworkCore;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed partial class MessengerService
{
    private const int PageSize = 40;

    public async Task<MessagePage> Timeline(
        Guid chatId, Guid userId, Guid? before = null, Guid? after = null, Guid? around = null)
    {
        if (new[] { before, after, around }.Count(id => id.HasValue) > 1)
            throw new ApiException(400, "Укажите только одну позицию для загрузки сообщений.");
        await access.Chat(chatId, userId);
        await RequireTextChat(chatId);

        var cursorId = before ?? after ?? around;
        var cursor = cursorId is { } id ? await FindMessageCursor(id, userId, chatId) : null;
        if (around is { } target && cursor is { Deleted: false })
        {
            var older = await ReadTimelineIds(chatId, cursor, false, PageSize / 2 + 1);
            var newer = await ReadTimelineIds(chatId, cursor, true, PageSize / 2);
            var left = older.Take(PageSize / 2).Reverse();
            var right = newer.Take(PageSize / 2 - 1);
            Guid[] ids = [.. left, target, .. right];
            return new(await ReadMessages(ids, userId),
                older.Length > PageSize / 2 ? ids[0] : null,
                newer.Length >= PageSize / 2 ? ids[^1] : null);
        }
        if (around.HasValue)
            throw new ApiException(404, "Сообщение удалено.");

        var forward = after.HasValue;
        var page = await ReadTimelineIds(chatId, cursor, forward, PageSize + 1);
        var items = page.Take(PageSize).ToArray();
        if (!forward)
            Array.Reverse(items);
        return new(await ReadMessages(items, userId),
            !forward && page.Length > PageSize ? items[0] : null,
            forward && page.Length > PageSize ? items[^1] : null);
    }

    public async Task<MessagePage> PinPage(Guid chatId, Guid userId, int offset)
    {
        await access.Chat(chatId, userId);
        await RequireTextChat(chatId);
        var ids = await db.Messages.AsNoTracking().Where(message =>
                message.ChatId == chatId && message.PinnedAtUtc != null && message.DeletedAtUtc == null)
            .OrderByDescending(message => message.PinnedAtUtc).ThenBy(message => message.Id)
            .Skip(Math.Max(offset, 0)).Take(PageSize + 1).Select(message => message.Id).ToArrayAsync();
        return new(await ReadMessages(ids.Take(PageSize).ToArray(), userId), null,
            ids.Length > PageSize ? ids[PageSize - 1] : null);
    }

    public async Task<ChatMessage[]> MessageSnapshot(Guid chatId, Guid userId, Guid[] ids)
    {
        await access.Chat(chatId, userId);
        var visible = await db.Messages.AsNoTracking().Where(message =>
                message.ChatId == chatId && message.DeletedAtUtc == null && ids.Contains(message.Id))
            .Select(message => message.Id).ToArrayAsync();
        return await ReadMessages(visible, userId);
    }

    private async Task<MessageCursor> FindMessageCursor(Guid id, Guid userId, Guid? chatId = null) =>
        await db.Database.SqlQuery<MessageCursor>($"""
            SELECT m."Id", julianday(m."SentAt") AS "Time", m."DeletedAtUtc" IS NOT NULL AS "Deleted"
            FROM "Messages" m
            JOIN "ChatParticipants" p ON p."ChatId" = m."ChatId" AND p."UserId" = {userId} AND p."Active" = 1
            WHERE m."Id" = {id} AND ({chatId} IS NULL OR m."ChatId" = {chatId})
            """).SingleOrDefaultAsync() ?? throw new ApiException(404, "Сообщение недоступно.");

    private Task<Guid[]> ReadTimelineIds(Guid chatId, MessageCursor? cursor, bool forward, int limit)
    {
        // Keep the comparison and sort in the same direction. Id breaks ties at SQLite's timestamp precision.
        var time = cursor?.Time;
        var id = cursor?.Id;
        if (forward)
            return db.Database.SqlQuery<Guid>($"""
                SELECT "Id" AS "Value" FROM "Messages"
                WHERE "ChatId" = {chatId} AND "DeletedAtUtc" IS NULL
                    AND (julianday("SentAt"), "Id") > ({time}, {id})
                ORDER BY julianday("SentAt"), "Id"
                LIMIT {limit}
                """).ToArrayAsync();

        return db.Database.SqlQuery<Guid>($"""
            SELECT "Id" AS "Value" FROM "Messages"
            WHERE "ChatId" = {chatId} AND "DeletedAtUtc" IS NULL
                AND ({time} IS NULL OR (julianday("SentAt"), "Id") < ({time}, {id}))
            ORDER BY julianday("SentAt") DESC, "Id" DESC
            LIMIT {limit}
            """).ToArrayAsync();
    }

    private sealed class MessageCursor
    {
        public Guid Id { get; set; }
        public double Time { get; set; }
        public bool Deleted { get; set; }
    }
}
