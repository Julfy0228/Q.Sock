using System.Buffers.Binary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/avatars")]
public sealed class AvatarsController(
    ChatDbContext db, AccessService access, IHubContext<ChatHub> hub
) : ControllerBase
{
    private const int MaximumSize = 1024 * 1024;

    [HttpGet("{id:guid}/{version:guid}")]
    public async Task<IActionResult> GetImage(Guid id, Guid version)
    {
        await access.User(User.UserId());
        var image = await db.Users.AsNoTracking()
            .Where(user => user.Id == id && !user.IsSuspended && user.AvatarVersion == version)
            .Select(user => user.AvatarData).SingleOrDefaultAsync();
        if (image is null)
            return NotFound();
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image, "image/png");
    }

    [HttpPost("me"), RequestSizeLimit(MaximumSize + 8192)]
    public async Task<IActionResult> Set(IFormFile file, CancellationToken cancellation)
    {
        var user = await access.User(User.UserId());
        if (file.Length is < 33 or > MaximumSize)
            throw new ApiException(400, "Изображение должно быть до 1 МБ.");
        using var image = new MemoryStream((int)file.Length);
        await file.CopyToAsync(image, cancellation);
        var bytes = image.ToArray();
        if (!IsAvatarPng(bytes))
            throw new ApiException(400, "Загрузите PNG размером до 512 × 512 пикселей.");
        user.AvatarData = bytes;
        user.AvatarVersion = Guid.NewGuid();
        await db.SaveChangesAsync(cancellation);
        await NotifyContacts(user.Id);
        return Ok(new { user.AvatarVersion });
    }

    [HttpDelete("me")]
    public async Task<IActionResult> Remove()
    {
        var user = await access.User(User.UserId());
        user.AvatarData = null;
        user.AvatarVersion = null;
        await db.SaveChangesAsync();
        await NotifyContacts(user.Id);
        return NoContent();
    }

    private async Task NotifyContacts(Guid id)
    {
        var contacts = await db.ChatParticipants
            .Where(member => member.Active && db.ChatParticipants.Any(own =>
                own.UserId == id && own.Active && own.ChatId == member.ChatId))
            .Select(member => member.UserId).Distinct().ToListAsync();
        if (!contacts.Contains(id))
            contacts.Add(id);
        await hub.Clients.Users(contacts.Select(user => user.ToString()))
            .SendAsync("Changed", new { kind = "avatar", userId = id });
    }

    private static bool IsAvatarPng(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        return bytes.StartsWith(signature) && bytes.Slice(12, 4).SequenceEqual("IHDR"u8) &&
            BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(16, 4)) is >= 1 and <= 512 &&
            BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(20, 4)) is >= 1 and <= 512;
    }
}
