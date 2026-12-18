using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/storage")]
public sealed class AdminStorageController(ChatDbContext db, AccessService access,
    IWebHostEnvironment env, IConfiguration configuration, S3AttachmentStorage? objects = null) : ControllerBase
{
    private Guid Me => User.UserId();
    private string Root => Path.GetFullPath(configuration["Storage:Directory"]
        ?? Path.Combine(env.ContentRootPath, "storage"));

    [HttpGet("summary")]
    public async Task<object> Summary()
    {
        await access.Admin(Me);
        var total = await db.Attachments.CountAsync();
        var bytes = await db.Attachments.SumAsync(a => (long?)a.Size) ?? 0;
        var drafts = await db.Attachments.CountAsync(a => a.MessageId == null);
        var byKind = await db.Attachments.GroupBy(a => a.Kind)
            .Select(g => new { kind = g.Key, count = g.Count(), bytes = g.Sum(a => a.Size) })
            .OrderByDescending(g => g.bytes).ToArrayAsync();
        long? diskFreeBytes = null;
        long? diskTotalBytes = null;
        try
        {
            var root = Root;
            var drive = DriveInfo.GetDrives().Where(d =>
                IsOnDrive(root, d.RootDirectory.FullName))
                .OrderByDescending(d => d.RootDirectory.FullName.Length).FirstOrDefault();
            if (drive is not null && drive.IsReady)
            {
                diskFreeBytes = drive.AvailableFreeSpace;
                diskTotalBytes = drive.TotalSize;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new { total, bytes, drafts, byKind, diskFreeBytes, diskTotalBytes, s3Enabled = objects?.Enabled == true,
            s3Writes = objects is not null && await objects.WritesRemote(db),
            backupHours = configuration.GetValue<int>("Storage:S3:BackupIntervalHours") };
    }

    [HttpGet("attachments")]
    public async Task<object> Attachments(string? kind = null, long minBytes = 0, int offset = 0, int limit = 50)
    {
        await access.Admin(Me);
        if (offset < 0 || limit is < 1 or > 100 || minBytes < 0 || kind?.Length > 32)
            throw new ApiException(400, "Некорректный фильтр.");
        var query = db.Attachments.AsNoTracking().Where(a => a.Size >= minBytes);
        if (!string.IsNullOrWhiteSpace(kind)) query = query.Where(a => a.Kind == kind);
        var total = await query.CountAsync();
        var rows = await query.OrderByDescending(a => a.Size).ThenBy(a => a.Id)
            .Skip(offset).Take(limit).Select(a => new
            {
                a.Id, a.Kind, a.Size, a.StorageKey, attached = a.MessageId != null
            }).ToArrayAsync();
        var root = Root;
        var items = await Task.WhenAll(rows.Select(async a => new
        {
            a.Id, a.Kind, a.Size, a.attached,
            integrity = await CheckStorage(root, a.StorageKey, a.Size, HttpContext.RequestAborted),
        }));
        return new { total, items };
    }

    [HttpGet("orphans")]
    public async Task<object> Orphans(CancellationToken cancellationToken = default)
    {
        await access.Admin(Me);
        var root = Root;
        var cutoff = DateTime.UtcNow.AddHours(-24);
        var known = (await db.Attachments.AsNoTracking().Select(a => a.StorageKey)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        var count = 0;
        var skipped = 0;
        try
        {
            if (Directory.Exists(root))
            {
                foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Guid.TryParseExact(file.Name, "N", out _) || known.Contains(file.Name))
                        continue;
                    try
                    {
                        if ((file.Attributes & FileAttributes.ReparsePoint) != 0 || file.LastWriteTimeUtc >= cutoff)
                        {
                            skipped++;
                            continue;
                        }
                        bytes += file.Length;
                        count++;
                    }
                    catch (IOException) { skipped++; }
                    catch (UnauthorizedAccessException) { skipped++; }
                }
            }
        }
        catch (IOException) { throw new ApiException(503, "Хранилище недоступно."); }
        catch (UnauthorizedAccessException) { throw new ApiException(503, "Хранилище недоступно."); }
        return new { count, bytes, skipped, minimumAgeHours = 24 };
    }

    [HttpPost("cleanup")]
    public async Task<object> Cleanup(bool confirm = false, int limit = 100, CancellationToken cancellationToken = default)
    {
        await access.Admin(Me);
        if (!confirm || limit is < 1 or > 100)
            throw new ApiException(400, "Подтвердите очистку. Допустимо от 1 до 100 файлов.");
        var root = Root;
        var cutoff = DateTime.UtcNow.AddHours(-24);
        var candidates = new List<string>();
        var known = (await db.Attachments.AsNoTracking().Select(a => a.StorageKey)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (Directory.Exists(root))
                foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.TopDirectoryOnly))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Guid.TryParseExact(file.Name, "N", out _) || known.Contains(file.Name)) continue;
                    try
                    {
                        if (Eligible(file, cutoff)) candidates.Add(file.Name);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    if (candidates.Count >= limit) break;
                }
        }
        catch (IOException) { throw new ApiException(503, "Хранилище недоступно."); }
        catch (UnauthorizedAccessException) { throw new ApiException(503, "Хранилище недоступно."); }

        using var lease = await StorageMutationGate.Enter(cancellationToken);
        // Upload and forward cannot publish new attachment references during this section.
        await access.Admin(Me);
        known = (await db.Attachments.AsNoTracking().Select(a => a.StorageKey)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        cancellationToken.ThrowIfCancellationRequested();
        var operation = Guid.NewGuid();
        access.Audit(Me, "storage.cleanup.start", new { operation, candidates = candidates.Count });
        await db.SaveChangesAsync(cancellationToken);
        var deleted = 0;
        var skipped = 0;
        var failed = 0;
        long bytes = 0;
        foreach (var key in candidates)
        {
            if (known.Contains(key)) { skipped++; continue; }
            try
            {
                var file = new FileInfo(Path.Combine(root, key));
                if (!Eligible(file, cutoff)) { skipped++; continue; }
                var size = file.Length;
                file.Delete();
                deleted++;
                bytes += size;
            }
            catch (IOException) { failed++; }
            catch (UnauthorizedAccessException) { failed++; }
        }
        var result = new { operation, deleted, bytes, skipped, failed };
        // Finish the bounded operation and its audit even if the HTTP client disconnects.
        access.Audit(Me, "storage.cleanup.finish", result);
        await db.SaveChangesAsync(CancellationToken.None);
        return result;
    }

    private static bool Eligible(FileInfo file, DateTime cutoff) =>
        file.Exists && (file.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0
            && file.LastWriteTimeUtc < cutoff;

    private static bool IsOnDrive(string root, string driveRoot)
    {
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var prefix = Path.EndsInDirectorySeparator(driveRoot)
            ? driveRoot : driveRoot + Path.DirectorySeparatorChar;
        return root.StartsWith(prefix, comparison)
            || string.Equals(Path.TrimEndingDirectorySeparator(root),
                Path.TrimEndingDirectorySeparator(driveRoot), comparison);
    }

    private async Task<string> CheckStorage(string root, string key, long size, CancellationToken cancellation)
    {
        var local = CheckFile(root, key, size);
        if (local != "missing" || objects?.Enabled != true) return local;
        try
        {
            var remoteSize = await objects.AttachmentSize(key, cancellation);
            return remoteSize is null ? "missing" : remoteSize == size ? "ok" : "size-mismatch";
        }
        catch (ApiException) { return "unavailable"; }
    }

    private static string CheckFile(string root, string key, long expectedSize)
    {
        // Only generated flat storage keys are eligible for filesystem access.
        if (!Guid.TryParseExact(key, "N", out _)) return "invalid-key";
        try
        {
            var file = new FileInfo(Path.Combine(root, key));
            if (!file.Exists) return "missing";
            if ((file.Attributes & FileAttributes.ReparsePoint) != 0) return "unsafe";
            return file.Length == expectedSize ? "ok" : "size-mismatch";
        }
        catch (IOException) { return "unavailable"; }
        catch (UnauthorizedAccessException) { return "unavailable"; }
    }
}
