using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/chats/{chatId:guid}/photos")]
public sealed class MessengerPhotosController(ChatDbContext db, AccessService access) : ControllerBase
{
    private const int PageRadius = 20;

    [HttpGet("{photoId:guid}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<PhotoGalleryPage> Get(Guid chatId, Guid photoId, CancellationToken token)
    {
        await access.Chat(chatId, User.UserId());
        var anchor = await db.Database.SqlQuery<PhotoCursor>(
            $"""
            SELECT julianday(m."SentAt") AS "Time", m."Id" AS "MessageId", a.rowid AS "Position"
            FROM "Attachments" a JOIN "Messages" m ON a."MessageId" = m."Id"
            WHERE a."Id" = {photoId} AND a."ChatId" = {chatId} AND m."ChatId" = {chatId}
                AND a."Kind" = 'image' AND m."DeletedAtUtc" IS NULL
            """)
            .SingleOrDefaultAsync(token);
        if (anchor is null)
            throw new ApiException(404, "Фото не найдено.");

        var previous = await db.Database.SqlQuery<PhotoGalleryItem>(
            $"""
            SELECT a."Id", m."Id" AS "MessageId", a."Name", a."ContentType"
            FROM "Attachments" a JOIN "Messages" m ON a."MessageId" = m."Id"
            WHERE a."ChatId" = {chatId} AND m."ChatId" = {chatId}
                AND a."Kind" = 'image' AND m."DeletedAtUtc" IS NULL
                AND (julianday(m."SentAt"), m."Id", a.rowid) <= ({anchor.Time}, {anchor.MessageId}, {anchor.Position})
            ORDER BY julianday(m."SentAt") DESC, m."Id" DESC, a.rowid DESC
            LIMIT {PageRadius + 2}
            """).ToArrayAsync(token);
        var next = await db.Database.SqlQuery<PhotoGalleryItem>(
            $"""
            SELECT a."Id", m."Id" AS "MessageId", a."Name", a."ContentType"
            FROM "Attachments" a JOIN "Messages" m ON a."MessageId" = m."Id"
            WHERE a."ChatId" = {chatId} AND m."ChatId" = {chatId}
                AND a."Kind" = 'image' AND m."DeletedAtUtc" IS NULL
                AND (julianday(m."SentAt"), m."Id", a.rowid) > ({anchor.Time}, {anchor.MessageId}, {anchor.Position})
            ORDER BY julianday(m."SentAt"), m."Id", a.rowid
            LIMIT {PageRadius + 1}
            """).ToArrayAsync(token);

        if (!previous.Any(photo => photo.Id == photoId))
            throw new ApiException(404, "Фото не найдено.");
        return new PhotoGalleryPage(
            [.. previous.Take(PageRadius + 1).Reverse(), .. next.Take(PageRadius)],
            previous.Length > PageRadius + 1,
            next.Length > PageRadius);
    }

    private sealed class PhotoCursor
    {
        public double Time { get; set; }
        public Guid MessageId { get; set; }
        public long Position { get; set; }
    }
}
