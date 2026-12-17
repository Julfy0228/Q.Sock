using System.IO.Compression;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/backup/archive")]
public sealed class PortableBackupController(ChatDbContext db, AccessService access,
    IWebHostEnvironment environment, IConfiguration configuration, S3AttachmentStorage? objects = null) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Download(CancellationToken cancellation)
    {
        await access.Admin(User.UserId());
        var directory = Directory.CreateTempSubdirectory("qsock-backup-");
        var snapshot = Path.Combine(directory.FullName, "chat.db");
        var archivePath = Path.Combine(directory.FullName, "backup.zip");
        var createdAt = DateTimeOffset.UtcNow;
        try
        {
            using (await StorageMutationGate.Enter(cancellation))
            {
                await using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
                {
                    DataSource = snapshot, Pooling = false,
                }.ToString());
                await copy.OpenAsync(cancellation);
                await db.Database.OpenConnectionAsync(cancellation);
                try { ((SqliteConnection)db.Database.GetDbConnection()).BackupDatabase(copy); }
                finally { await db.Database.CloseConnectionAsync(); }

                await using var command = copy.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=DELETE";
                await command.ExecuteNonQueryAsync(cancellation);
                await using var output = new FileStream(archivePath, FileMode.CreateNew, FileAccess.Write);
                using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
                var root = configuration["Storage:Directory"] ?? Path.Combine(environment.ContentRootPath, "storage");
                command.CommandText = "SELECT DISTINCT StorageKey, Size FROM Attachments ORDER BY StorageKey";
                var count = 0;
                await using (var rows = await command.ExecuteReaderAsync(cancellation))
                {
                    while (await rows.ReadAsync(cancellation))
                    {
                        var key = rows.GetString(0);
                        if (!Guid.TryParseExact(key, "N", out _))
                            throw new ApiException(409, "В базе обнаружен некорректный ключ вложения.");
                        var source = Path.Combine(root, key);
                        var info = new FileInfo(source);
                        var expectedSize = rows.GetInt64(1);
                        if (info.Exists && info.Length == expectedSize && (info.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            await AddEntry(archive, "storage/" + key, source, CompressionLevel.NoCompression, cancellation);
                        }
                        else
                        {
                            using var remote = objects is null ? null : await objects.OpenAttachment(key, cancellation);
                            if (remote is null || remote.ContentLength != expectedSize)
                                throw new ApiException(409, "Хранилище содержит недостающие или повреждённые вложения.");
                            await using var entry = archive.CreateEntry("storage/" + key, CompressionLevel.NoCompression).Open();
                            await remote.ResponseStream.CopyToAsync(entry, cancellation);
                        }
                        count++;
                    }
                }
                if (objects?.Enabled == true)
                    await CopyRemoteImages(copy, objects, cancellation);
                // The SQLite projection contains the text from the same transaction as its object pointer.
                command.CommandText = "UPDATE Messages SET BodyVersion = NULL WHERE BodyVersion IS NOT NULL";
                await command.ExecuteNonQueryAsync(cancellation);
                await copy.CloseAsync();
                await AddEntry(archive, "chat.db", snapshot, CompressionLevel.Fastest, cancellation);
                await using var manifest = archive.CreateEntry("manifest.json").Open();
                await JsonSerializer.SerializeAsync(manifest, new
                {
                    format = "qsock-backup", version = 1, createdAt, database = "chat.db", attachmentRoot = "storage/", attachments = count,
                }, cancellationToken: cancellation);
            }

            var download = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 65536, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
            Response.OnCompleted(() => { Directory.Delete(directory.FullName, recursive: true); return Task.CompletedTask; });
            return File(download, "application/zip", $"qsock-{createdAt:yyyyMMdd-HHmmss}.zip");
        }
        catch
        {
            Directory.Delete(directory.FullName, recursive: true);
            throw;
        }
    }

    private static async Task CopyRemoteImages(SqliteConnection snapshot, S3AttachmentStorage objects, CancellationToken cancellation)
    {
        var content = new List<(string Kind, string Id, string Version)>();
        await using var command = snapshot.CreateCommand();
        command.CommandText = """
            SELECT 'user', Id, AvatarVersion FROM AspNetUsers WHERE AvatarVersion IS NOT NULL AND AvatarData IS NULL
            UNION ALL SELECT 'space', Id, AvatarVersion FROM Spaces WHERE AvatarVersion IS NOT NULL AND AvatarData IS NULL
            UNION ALL SELECT 'banner', u.Id, u.BannerImageVersion FROM AspNetUsers u
            WHERE u.BannerImageVersion IS NOT NULL AND NOT EXISTS (SELECT 1 FROM UserProfileBanners b WHERE b.UserId = u.Id)
            """;
        await using (var reader = await command.ExecuteReaderAsync(cancellation))
        {
            while (await reader.ReadAsync(cancellation))
                content.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2)));
        }
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var data = command.Parameters.Add("$data", SqliteType.Blob);
        foreach (var image in content)
        {
            data.Value = await objects.ReadImage(image.Kind, Guid.Parse(image.Id), Guid.Parse(image.Version), cancellation)
                ?? throw new ApiException(409, "В объектном хранилище отсутствует изображение профиля или пространства.");
            id.Value = image.Id;
            command.CommandText = image.Kind switch
            {
                "user" => "UPDATE AspNetUsers SET AvatarData = $data WHERE Id = $id",
                "space" => "UPDATE Spaces SET AvatarData = $data WHERE Id = $id",
                _ => "INSERT INTO UserProfileBanners (UserId, Data) VALUES ($id, $data)",
            };
            await command.ExecuteNonQueryAsync(cancellation);
        }
    }

    private static async Task AddEntry(ZipArchive archive, string name, string path, CompressionLevel compression,
        CancellationToken cancellation)
    {
        await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true);
        await using var target = archive.CreateEntry(name, compression).Open();
        await source.CopyToAsync(target, cancellation);
    }
}
