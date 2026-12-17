using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/storage/s3")]
public sealed class AdminS3MigrationController(ChatDbContext db, AccessService access, S3AttachmentStorage objects,
    IWebHostEnvironment environment, IConfiguration configuration) : ControllerBase
{
    [HttpPost("migrate")]
    public async Task<object> Migrate(CancellationToken cancellation)
    {
        var me = User.UserId();
        await access.Admin(me);
        if (!objects.Enabled)
            throw new ApiException(409, "Объектное хранилище S3 ещё не настроено.");

        using var gate = await StorageMutationGate.Enter(cancellation);
        var root = configuration["Storage:Directory"] ?? Path.Combine(environment.ContentRootPath, "storage");
        var migrated = 0;
        const int batchSize = 10;
        if (Directory.Exists(root))
        {
            foreach (var file in new DirectoryInfo(root).EnumerateFiles())
            {
                cancellation.ThrowIfCancellationRequested();
                if (!Guid.TryParseExact(file.Name, "N", out _) || (file.Attributes & FileAttributes.ReparsePoint) != 0)
                    continue;
                var sizes = await db.Attachments.AsNoTracking().Where(row => row.StorageKey == file.Name)
                    .Select(row => row.Size).Distinct().ToArrayAsync(cancellation);
                if (sizes.Length == 0) continue;
                if (sizes.Length != 1 || sizes[0] != file.Length)
                    throw new ApiException(409, "Найдено вложение, размер которого отличается от записи в базе.");

                await using (var data = file.OpenRead())
                {
                    var expectedHash = await SHA256.HashDataAsync(data, cancellation);
                    data.Position = 0;
                    await objects.PutAttachment(file.Name, data, cancellation);
                    using var remote = await objects.OpenAttachment(file.Name, cancellation);
                    if (remote is null || remote.ContentLength != file.Length ||
                        !(await SHA256.HashDataAsync(remote.ResponseStream, cancellation)).AsSpan().SequenceEqual(expectedHash))
                        throw new ApiException(503, "Проверка копии вложения в S3 не прошла.");
                }
                file.Delete();
                if (++migrated == batchSize) break;
            }
        }

        if (migrated < batchSize)
            migrated += await MoveImages(batchSize - migrated, cancellation);
        if (objects.StoreMessageBodies && migrated < batchSize)
            migrated += await MoveMessages(batchSize - migrated, cancellation);
        access.Audit(me, "storage.s3.migrate", new { migrated });
        await db.SaveChangesAsync(CancellationToken.None);
        return new { migrated, more = migrated == batchSize };
    }

    private async Task<int> MoveMessages(int limit, CancellationToken cancellation)
    {
        var messages = await db.Messages.AsNoTracking().Where(message => message.BodyVersion == null &&
                message.DeletedAtUtc == null && !message.IsSystem && message.Text != "")
            .OrderBy(message => message.Id).Take(limit)
            .Select(message => new { message.Id, message.Text }).ToArrayAsync(cancellation);
        foreach (var message in messages)
        {
            var version = await objects.PutMessage(message.Id, message.Text, cancellation);
            if (await objects.ReadMessage(message.Id, version, cancellation) != message.Text)
                throw new ApiException(503, "Проверка копии сообщения в S3 не прошла.");
            await db.Messages.Where(row => row.Id == message.Id && row.BodyVersion == null &&
                    row.DeletedAtUtc == null && row.Text == message.Text)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.BodyVersion, version), cancellation);
        }
        return messages.Length;
    }

    private async Task<int> MoveImages(int limit, CancellationToken cancellation)
    {
        var users = db.Users.AsNoTracking().Where(user => user.AvatarVersion != null && user.AvatarData != null)
            .Select(user => new { Kind = "user", user.Id, Version = user.AvatarVersion!.Value, Data = user.AvatarData! });
        var spaces = db.Spaces.AsNoTracking().Where(space => space.AvatarVersion != null && space.AvatarData != null)
            .Select(space => new { Kind = "space", space.Id, Version = space.AvatarVersion!.Value, Data = space.AvatarData! });
        var banners = db.UserProfileBanners.AsNoTracking().Join(db.Users.Where(user => user.BannerImageVersion != null),
            banner => banner.UserId, user => user.Id,
            (banner, user) => new { Kind = "banner", user.Id, Version = user.BannerImageVersion!.Value, banner.Data });
        var images = await users.Concat(spaces).Concat(banners).Take(limit).ToArrayAsync(cancellation);
        foreach (var image in images)
        {
            await objects.PutImage(image.Kind, image.Id, image.Version, image.Data, cancellation);
            var stored = await objects.ReadImage(image.Kind, image.Id, image.Version, cancellation);
            if (stored is null || !stored.AsSpan().SequenceEqual(image.Data))
                throw new ApiException(503, "Проверка копии изображения в S3 не прошла.");

            switch (image.Kind)
            {
                case "user":
                    await db.Users.Where(user => user.Id == image.Id && user.AvatarVersion == image.Version)
                        .ExecuteUpdateAsync(update => update.SetProperty(user => user.AvatarData, (byte[]?)null), cancellation);
                    break;
                case "space":
                    await db.Spaces.Where(space => space.Id == image.Id && space.AvatarVersion == image.Version)
                        .ExecuteUpdateAsync(update => update.SetProperty(space => space.AvatarData, (byte[]?)null), cancellation);
                    break;
                default:
                    await db.UserProfileBanners.Where(banner => banner.UserId == image.Id && db.Users.Any(user =>
                            user.Id == image.Id && user.BannerImageVersion == image.Version)).ExecuteDeleteAsync(cancellation);
                    break;
            }
        }
        return images.Length;
    }

}
