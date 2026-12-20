using System.Buffers.Binary;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/avatars")]
public sealed class AvatarsController(
    ChatDbContext db, AccessService access, IHubContext<ChatHub> hub, FileStoragePool? objects = null
) : ControllerBase
{
    private const int MaximumSize = 1024 * 1024;
    private const int AvatarDimension = 512;
    private const int BannerWidth = 1024;
    private const int BannerHeight = 256;

    [HttpGet("space/{id:guid}/{version:guid}")]
    public async Task<IActionResult> GetSpaceImage(Guid id, Guid version)
    {
        var me = User.UserId();
        await access.User(me);
        if (!await db.SpaceMembers.AnyAsync(member => member.SpaceId == id && member.UserId == me && member.Active))
            return NotFound();
        var image = await db.Spaces.AsNoTracking().Where(space => space.Id == id && space.AvatarVersion == version)
            .Select(space => new { Data = space.AvatarData }).SingleOrDefaultAsync();
        return image is null ? NotFound() : await StoredImage(image.Data, "space", id, version);
    }

    [HttpPost("space/{id:guid}"), RequestSizeLimit(MaximumSize + 8192)]
    public async Task<IActionResult> SetSpace(Guid id, IFormFile file, CancellationToken cancellation)
    {
        var space = await access.ManageSpace(id, User.UserId());
        var data = await ReadPng(file, AvatarDimension, AvatarDimension, cancellation);
        using var lease = await StorageMutationGate.Enter(cancellation);
        var version = Guid.NewGuid();
        space.AvatarData = await StoreImage(data, "space", id, version, cancellation);
        space.AvatarVersion = version;
        await db.SaveChangesAsync(cancellation);
        await NotifySpace(id);
        return Ok(new { space.AvatarVersion });
    }

    [HttpDelete("space/{id:guid}")]
    public async Task<IActionResult> RemoveSpace(Guid id)
    {
        var space = await access.ManageSpace(id, User.UserId());
        space.AvatarData = null;
        space.AvatarVersion = null;
        await db.SaveChangesAsync();
        await NotifySpace(id);
        return NoContent();
    }

    private async Task NotifySpace(Guid id)
    {
        var members = await db.SpaceMembers.Where(member => member.SpaceId == id && member.Active)
            .Select(member => member.UserId.ToString()).ToArrayAsync();
        await hub.Clients.Users(members).SendAsync("Changed", new { kind = "avatar", spaceId = id });
    }

    [HttpGet("{id:guid}/{version:guid}")]
    public async Task<IActionResult> GetImage(Guid id, Guid version)
    {
        await access.User(User.UserId());
        var image = await db.Users.AsNoTracking()
            .Where(user => user.Id == id && !user.IsSuspended && user.AvatarVersion == version)
            .Select(user => new { Data = user.AvatarData }).SingleOrDefaultAsync();
        return image is null ? NotFound() : await StoredImage(image.Data, "user", id, version);
    }

    [HttpPost("me"), RequestSizeLimit(MaximumSize + 8192)]
    public async Task<IActionResult> Set(IFormFile file, CancellationToken cancellation)
    {
        var user = await access.User(User.UserId());
        var data = await ReadPng(file, AvatarDimension, AvatarDimension, cancellation);
        using var lease = await StorageMutationGate.Enter(cancellation);
        var version = Guid.NewGuid();
        user.AvatarData = await StoreImage(data, "user", user.Id, version, cancellation);
        user.AvatarVersion = version;
        await db.SaveChangesAsync(cancellation);
        await NotifyContacts(user.Id);
        return Ok(new { user.AvatarVersion });
    }

    [HttpGet("banner/{id:guid}/{version:guid}")]
    public async Task<IActionResult> GetBanner(Guid id, Guid version)
    {
        await access.User(User.UserId());
        if (!await db.Users.AnyAsync(user => user.Id == id && !user.IsSuspended && user.BannerImageVersion == version))
            return NotFound();
        var image = await db.UserProfileBanners.AsNoTracking().Where(banner => banner.UserId == id)
            .Select(banner => banner.Data).SingleOrDefaultAsync();
        return await StoredImage(image, "banner", id, version);
    }

    [HttpPost("me/banner"), RequestSizeLimit(MaximumSize + 8192)]
    public async Task<IActionResult> SetBanner(IFormFile file, CancellationToken cancellation)
    {
        var data = await ReadPng(file, BannerWidth, BannerHeight, cancellation);
        using var lease = await StorageMutationGate.Enter(cancellation);
        var id = User.UserId();
        var version = Guid.NewGuid();
        await access.User(id);
        var localData = await StoreImage(data, "banner", id, version, cancellation);
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellation))
        {
            var user = await access.User(id);
            var banner = await db.UserProfileBanners.FindAsync([id], cancellation);
            if (localData is null)
            {
                if (banner is not null) db.UserProfileBanners.Remove(banner);
            }
            else if (banner is null)
                db.UserProfileBanners.Add(new UserProfileBannerEntity { UserId = id, Data = localData });
            else
                banner.Data = localData;
            user.BannerImageVersion = version;
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            await db.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
        }
        await NotifyContacts(id, "profile");
        return Ok(new { BannerImageVersion = version });
    }

    [HttpDelete("me/banner")]
    public async Task<IActionResult> RemoveBanner(CancellationToken cancellation)
    {
        var id = User.UserId();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellation))
        {
            var user = await access.User(id);
            await db.UserProfileBanners.Where(banner => banner.UserId == id).ExecuteDeleteAsync(cancellation);
            user.BannerImageVersion = null;
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            await db.SaveChangesAsync(cancellation);
            await transaction.CommitAsync(cancellation);
        }
        await NotifyContacts(id, "profile");
        return NoContent();
    }

    private async Task<byte[]?> StoreImage(byte[] data, string kind, Guid id, Guid version, CancellationToken cancellation)
    {
        if (objects == null) return data;
        using var source = new MemoryStream(data,false);
        return await objects.TryUpload(db,FileStoragePool.ImageKey(kind,id,version),source,"image/png",cancellation)
            ? null : data;
    }

    private async Task<IActionResult> StoredImage(byte[]? data, string kind, Guid id, Guid version)
    {
        if (data is null && objects?.Enabled == true)
            data = await objects.ReadImage(kind, id, version, HttpContext.RequestAborted);
        return data is null ? NotFound() : VersionedImage(data);
    }

    private IActionResult VersionedImage(byte[] image)
    {
        Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(image, "image/png");
    }

    private static async Task<byte[]> ReadPng(IFormFile file, int maximumWidth, int maximumHeight, CancellationToken cancellation)
    {
        if (file.Length is < 33 or > MaximumSize)
            throw new ApiException(400, "Изображение должно быть до 1 МБ.");
        using var image = new MemoryStream((int)file.Length);
        await file.CopyToAsync(image, cancellation);
        var bytes = image.ToArray();
        if (!IsPng(bytes, maximumWidth, maximumHeight))
            throw new ApiException(400, $"Загрузите PNG размером до {maximumWidth} × {maximumHeight} пикселей.");
        return bytes;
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

    private async Task NotifyContacts(Guid id, string kind = "avatar")
    {
        var contacts = await db.ChatParticipants
            .Where(member => member.Active && db.ChatParticipants.Any(own =>
                own.UserId == id && own.Active && own.ChatId == member.ChatId))
            .Select(member => member.UserId).Distinct().ToListAsync();
        if (!contacts.Contains(id))
            contacts.Add(id);
        await hub.Clients.Users(contacts.Select(user => user.ToString()))
            .SendAsync("Changed", new { kind, userId = id });
    }

    private static bool IsPng(ReadOnlySpan<byte> bytes, int maximumWidth, int maximumHeight)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        var width = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(16, 4));
        var height = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(20, 4));
        return bytes.StartsWith(signature) && bytes.Slice(12, 4).SequenceEqual("IHDR"u8) &&
            width > 0 && width <= maximumWidth && height > 0 && height <= maximumHeight;
    }
}
