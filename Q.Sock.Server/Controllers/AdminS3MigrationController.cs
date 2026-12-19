using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/storage/s3")]
public sealed class AdminS3MigrationController(ChatDbContext db, AccessService access, S3AttachmentStorage objects,
    IWebHostEnvironment environment, IConfiguration configuration) : ControllerBase
{
    public record Options(string Bucket,string Endpoint,string Region,string Prefix,string AccessKey,string SecretKey);

    [HttpPost("configure")]
    public async Task<object> Configure(Options input,[FromQuery] bool save,CancellationToken token)
    {
        var user=User.UserId();
        await access.Admin(user);
        if(string.IsNullOrWhiteSpace(input.Bucket)||string.IsNullOrWhiteSpace(input.Region)||
            string.IsNullOrWhiteSpace(input.AccessKey)||string.IsNullOrWhiteSpace(input.SecretKey)||
            (!string.IsNullOrEmpty(input.Endpoint)&&(!Uri.TryCreate(input.Endpoint,UriKind.Absolute,out var endpoint)
                ||endpoint.Scheme!="https"||endpoint.UserInfo!=""||endpoint.IsLoopback)))
            throw new ApiException(400,"Проверьте бакет, ключи, регион и HTTPS-адрес.");
        if(objects.Enabled && (input.Bucket!=configuration["Storage:S3:Bucket"] ||
            input.Endpoint!=(configuration["Storage:S3:Endpoint"]??"") ||
            input.Prefix!=(configuration["Storage:S3:Prefix"]??"qsock")))
            throw new ApiException(409,"Для смены бакета сначала верните данные локально и измените конфигурацию на сервере.");
        var json=System.Text.Json.JsonSerializer.Serialize(new{Storage=new{S3=input}});
        using var stream=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
        using var probe=new S3AttachmentStorage(new ConfigurationBuilder().AddJsonStream(stream).Build());
        try { await probe.Probe(token); }
        catch(Exception) when(!token.IsCancellationRequested){throw new ApiException(400,"Не удалось получить список объектов S3. Проверьте подключение и права.");}
        if(save)
        {
            using var gate=await StorageMutationGate.Enter(token);
            var path=Path.Combine(configuration["State:Directory"]??Path.Combine(environment.ContentRootPath,"state"),"storage-s3.json");
            var temp=path+"."+Guid.NewGuid().ToString("N");
            try{
                await System.IO.File.WriteAllTextAsync(temp,json,token);
                if(!OperatingSystem.IsWindows()) System.IO.File.SetUnixFileMode(temp,UnixFileMode.UserRead|UnixFileMode.UserWrite);
                System.IO.File.Move(temp,path,true);
            }finally{System.IO.File.Delete(temp);}
            access.Audit(user,"storage.s3.configure",new{input.Bucket});
            await db.SaveChangesAsync(token);
        }
        return new{saved=save};
    }

    [HttpGet("configuration")]
    public async Task<object> Configuration()
    {
        await access.Admin(User.UserId());
        var section=configuration.GetSection("Storage:S3");
        return new {bucket=section["Bucket"]??"",endpoint=section["Endpoint"]??"",region=section["Region"]??"us-east-1",prefix=section["Prefix"]??"qsock"};
    }

    [HttpPost("migrate")]
    public async Task<object> Migrate(CancellationToken cancellation, [FromQuery] bool local = false,
        [FromQuery] string? after = null, [FromQuery] bool incremental = false)
    {
        var me = User.UserId();
        await access.Admin(me);
        if (!objects.Enabled)
            throw new ApiException(409, "Объектное хранилище S3 ещё не настроено.");

        using var gate = await StorageMutationGate.Enter(cancellation);
        var root = configuration["Storage:Directory"] ?? Path.Combine(environment.ContentRootPath, "storage");
        if (after is not null && (!local || !Guid.TryParseExact(after, "N", out _)))
            throw new ApiException(400, "Неверная позиция переноса.");

        // Route new uploads to the destination before processing the first batch.
        if (await objects.WritesRemote(db, cancellation) == local)
        {
            var setting = await db.Settings.FindAsync([S3AttachmentStorage.LocalFilesKey], cancellation);
            if (setting is null)
                db.Settings.Add(setting = new SettingEntity { Id = S3AttachmentStorage.LocalFilesKey });
            setting.Json = local ? "true" : "false";
            access.Audit(me, "storage.destination", new { local });
            await db.SaveChangesAsync(cancellation);
        }

        var batchSize = incremental ? 1 : 10;
        if (local) return await RestoreLocal(root, after, batchSize, me, cancellation);
        var migrated = 0;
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
                    var uploaded = false;
                    // A successful PUT can precede visibility at the read gateway.
                    for (int attempt = 0; ; attempt++)
                    {
                        try
                        {
                            using var remote = await objects.OpenAttachment(file.Name, cancellation);
                            if (remote is null && !uploaded)
                            {
                                data.Position = 0;
                                await objects.PutAttachment(file.Name, data, cancellation);
                                uploaded = true;
                                continue;
                            }
                            if (remote is null)
                                throw new ApiException(503, $"После загрузки S3 не нашёл вложение {file.Name}. Локальная копия сохранена.");
                            var actual = await SHA256.HashDataAsync(remote.ResponseStream, cancellation);
                            if (!actual.AsSpan().SequenceEqual(expectedHash))
                                throw new ApiException(503, $"Содержимое вложения {file.Name} в S3 отличается. Локальная копия сохранена.");
                            break;
                        }
                        catch (Exception ex) when (ex is ApiException or IOException or HttpRequestException or Amazon.Runtime.AmazonClientException)
                        {
                            if (attempt >= 4)
                            {
                                if (ex is ApiException && ex.Message.Contains(file.Name)) throw;
                                throw new ApiException(503, $"Не удалось прочитать {file.Name} в S3. Проверьте доступ и целостность объекта. Локальная копия сохранена.");
                            }
                            await Task.Delay(400 << attempt, cancellation);
                        }
                    }
                }
                file.Delete();
                if (++migrated == batchSize) break;
            }
        }

        if (migrated < batchSize)
            migrated += await MoveImages(batchSize - migrated, cancellation);
        if(migrated<batchSize) migrated+=await objects.MovePlugins(root,false,batchSize-migrated,cancellation);
        access.Audit(me, "storage.s3.migrate", new { migrated });
        await db.SaveChangesAsync(CancellationToken.None);
        return new { migrated, more = migrated == batchSize };
    }

    private async Task<object> RestoreLocal(string root, string? after, int limit, Guid me, CancellationToken cancellation)
    {
        Directory.CreateDirectory(root);
        var query = db.Attachments.AsNoTracking();
        if (after is not null) query = query.Where(a => string.Compare(a.StorageKey, after) > 0);
        var files = await query.GroupBy(a => a.StorageKey).OrderBy(g => g.Key)
            .Select(g => new { Key = g.Key, Size = g.Min(a => a.Size), Largest = g.Max(a => a.Size) })
            .Take(limit).ToArrayAsync(cancellation);
        var migrated = 0;
        foreach (var file in files)
        {
            if (!Guid.TryParseExact(file.Key, "N", out _) || file.Size != file.Largest)
                throw new ApiException(409, "Некорректная запись вложения.");
            var target = new FileInfo(Path.Combine(root, file.Key));
            if (target.Exists)
            {
                if (target.Length != file.Size || (target.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ApiException(409, "Локальный файл не прошёл проверку.");
                continue;
            }

            using var remote = await objects.OpenAttachment(file.Key, cancellation);
            if (remote is null || remote.ContentLength != file.Size)
                throw new ApiException(409, "Вложение отсутствует в S3 или его размер отличается.");
            var temp = Path.Combine(root, $".restore-{Guid.NewGuid():N}");
            try
            {
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[65536];
                    int count;
                    while ((count = await remote.ResponseStream.ReadAsync(buffer, cancellation)) > 0)
                    {
                        hash.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellation);
                    }
                    output.Flush(flushToDisk: true);
                    output.Position = 0;
                    var actual = await SHA256.HashDataAsync(output, cancellation);
                    if (output.Length != file.Size || !actual.AsSpan().SequenceEqual(hash.GetHashAndReset()))
                        throw new ApiException(503, "Локальная копия не прошла проверку.");
                }
                System.IO.File.Move(temp, target.FullName);
                migrated++;
            }
            finally { System.IO.File.Delete(temp); }
        }
        var moreFiles = files.Length == limit;
        var images = moreFiles ? 0 : await RestoreImages(limit - files.Length, cancellation);
        if(!moreFiles && images<limit-files.Length)
            images+=await objects.MovePlugins(root,true,limit-files.Length-images,cancellation);
        migrated += images;
        if (migrated > 0) access.Audit(me, "storage.s3.restore", new { migrated });
        await db.SaveChangesAsync(cancellation);
        return new { migrated, more = moreFiles || images == limit - files.Length,
            after = files.LastOrDefault()?.Key ?? after };
    }

    private async Task<int> RestoreImages(int limit, CancellationToken cancellation)
    {
        var users = db.Users.Where(u => u.AvatarVersion != null && u.AvatarData == null)
            .Select(u => new { Kind = "user", u.Id, Version = u.AvatarVersion!.Value });
        var spaces = db.Spaces.Where(s => s.AvatarVersion != null && s.AvatarData == null)
            .Select(s => new { Kind = "space", s.Id, Version = s.AvatarVersion!.Value });
        var banners = db.Users.Where(u => u.BannerImageVersion != null &&
                !db.UserProfileBanners.Any(b => b.UserId == u.Id))
            .Select(u => new { Kind = "banner", u.Id, Version = u.BannerImageVersion!.Value });
        var images = await users.Concat(spaces).Concat(banners).Take(limit).ToArrayAsync(cancellation);
        foreach (var image in images)
        {
            var data = await objects.ReadImage(image.Kind, image.Id, image.Version, cancellation);
            if (data is not { Length: > 0 }) throw new ApiException(409, "В S3 отсутствует изображение профиля.");
            switch (image.Kind)
            {
                case "user":
                    await db.Users.Where(u => u.Id == image.Id && u.AvatarVersion == image.Version)
                        .ExecuteUpdateAsync(set => set.SetProperty(u => u.AvatarData, data), cancellation);
                    break;
                case "space":
                    await db.Spaces.Where(s => s.Id == image.Id && s.AvatarVersion == image.Version)
                        .ExecuteUpdateAsync(set => set.SetProperty(s => s.AvatarData, data), cancellation);
                    break;
                default:
                    await db.Database.ExecuteSqlInterpolatedAsync(
                        $"INSERT INTO UserProfileBanners (UserId, Data) SELECT Id, {data} FROM AspNetUsers WHERE Id = {image.Id} AND BannerImageVersion = {image.Version} ON CONFLICT DO NOTHING", cancellation);
                    break;
            }
        }
        return images.Length;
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
