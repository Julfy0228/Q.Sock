using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using System.Text.RegularExpressions;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/storage/stores")]
public sealed class FileStoresController(ChatDbContext db, AccessService access, FileStoragePool pool,
    IConfiguration config, IWebHostEnvironment host) : ControllerBase
{
    public record Input(string? Id, string Name, int Priority, long? LimitBytes, string Bucket, string Endpoint,
        string Region, string Prefix, string AccessKey, string SecretKey);

    [HttpGet]
    public async Task<object> List(CancellationToken ct)
    {
        await access.Admin(User.UserId());
        var (local, nodes) = await pool.Current(db, ct);
        var stores = await Task.WhenAll(nodes.Select(async n =>
        {
            var o = n.Options;
            long? used = null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                await n.Refresh(timeout.Token, true);
                used = n.Used;
            }
            catch (Exception) when (!ct.IsCancellationRequested) { }
            return new { o.Id, o.Name, o.Priority, o.LimitBytes, o.Bucket, o.Region, o.Endpoint, o.Prefix, usedBytes = used };
        }));
        return new { localPriority = local, stores, managed = pool.Managed };
    }

    [HttpPost]
    public async Task<object> Save(Input input, CancellationToken ct, [FromQuery] bool check = false)
    {
        var user = User.UserId();
        await access.Admin(user);
        if (input.Priority is < 0 or > 5) throw new ApiException(400, "Приоритет должен быть от 0 до 5.");
        using var gate = await StorageMutationGate.Enter(ct);
        var (local, nodes) = await pool.Current(db, ct);
        var id = input.Id ?? Guid.NewGuid().ToString("N");
        if (id == "local")
        {
            if (check) throw new ApiException(400, "Проверка доступна только для S3.");
            await pool.Commit(input.Priority, nodes, ct);
        }
        else
        {
            var old = nodes.SingleOrDefault(n => n.Options.Id == id);
            if (input.Id != null && old == null) throw new ApiException(404, "Хранилище не найдено.");
            var prefix = input.Prefix.Trim('/');
            if (string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 80 ||
                input.LimitBytes is <= 0 or > 9007199254740991 ||
                !Regex.IsMatch(input.Bucket, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,254}\z") ||
                !Regex.IsMatch(input.Region, @"\A[a-zA-Z0-9-]{1,63}\z") ||
                prefix.Length > 512 || prefix.Split('/').Any(s => s is "." or "..") ||
                input.Endpoint != "" && (!Uri.TryCreate(input.Endpoint, UriKind.Absolute, out var uri) ||
                  uri.Scheme != "https" || uri.IsLoopback || uri.UserInfo != "" || uri.Query != "" || uri.Fragment != ""))
                throw new ApiException(400, "Проверьте название, лимит, бакет, регион и HTTPS-адрес.");
            if (old != null && (input.Bucket != old.Options.Bucket || input.Endpoint != old.Options.Endpoint ||
                input.Region != old.Options.Region || prefix != old.Options.Prefix.Trim('/')))
                throw new ApiException(409, "Чтобы сменить адрес, добавьте отдельное хранилище.");
            if (nodes.Any(n => n != old && n.Options.Bucket == input.Bucket &&
                n.Options.Endpoint.TrimEnd('/').Equals(input.Endpoint.TrimEnd('/'), StringComparison.OrdinalIgnoreCase) &&
                Overlap(n.Options.Prefix, prefix)))
                throw new ApiException(409, "Этот бакет уже подключён с пересекающимся префиксом.");
            var keys = !string.IsNullOrWhiteSpace(input.AccessKey);
            if (keys != !string.IsNullOrWhiteSpace(input.SecretKey) || (old == null && !keys))
                throw new ApiException(400, "Укажите оба ключа доступа.");
            var options = new StoreOptions(id, input.Name.Trim(), input.Priority, input.LimitBytes, input.Bucket,
                input.Region, input.Endpoint, prefix, keys ? pool.Protect(input.AccessKey, input.SecretKey) : old?.Options.Credentials);
            var candidate = new StorageNode(options, keys ? pool.Create(options) : old!.Store);
            var committed = false;
            try
            {
                if (keys || check)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(20));
                    try { await candidate.Refresh(timeout.Token, true); }
                    catch (Exception) when (!ct.IsCancellationRequested)
                    { throw new ApiException(400, "Не удалось получить список объектов S3. Проверьте адрес, ключи и права."); }
                }
                if (check) return new { ok = true };
                await pool.Commit(local, old == null ? [.. nodes, candidate] :
                    nodes.Select(n => n == old ? candidate : n).ToArray(), ct);
                committed = true;
            }
            finally { if (keys && !committed) candidate.Store.Dispose(); }
        }
        access.Audit(user, "storage.configure", new { id, input.Priority });
        await db.SaveChangesAsync(ct);
        return new { id };
    }

    static bool Overlap(string a, string b)
    {
        a = a.Trim('/'); b = b.Trim('/');
        return a == "" || b == "" || (a + "/").StartsWith(b + "/", StringComparison.Ordinal) ||
            (b + "/").StartsWith(a + "/", StringComparison.Ordinal);
    }

    [HttpDelete("{id}")]
    public async Task<object> Remove(string id, [FromQuery] bool confirm, CancellationToken ct)
    {
        var user = User.UserId();
        await access.Admin(user);
        if (!confirm || id == "local") throw new ApiException(400, "Нельзя отключить хранилище.");
        using var gate = await StorageMutationGate.Enter(ct);
        var (local, nodes) = await pool.Current(db, ct);
        var node = nodes.SingleOrDefault(n => n.Options.Id == id) ?? throw new ApiException(404, "Хранилище не найдено.");
        if (id == "legacy" && config.GetValue<int>("Storage:S3:BackupIntervalHours") > 0)
            throw new ApiException(409, "Сначала отключите резервное копирование в этот бакет.");
        Dictionary<string, long> files;
        try { files = await node.Refresh(ct, true); }
        catch (Exception) when (!ct.IsCancellationRequested)
        { throw new ApiException(409, "Не удалось проверить содержимое бакета. Хранилище оставлено подключённым."); }
        await VerifyLocal(files, ct);
        var remaining = nodes.Where(n => n != node).ToArray();
        if (local == 0 && remaining.All(n => n.Options.Priority == 0))
            throw new ApiException(409, "Сначала включите запись на локальный диск или в другое хранилище.");
        await pool.Commit(local, remaining, ct);
        access.Audit(user, "storage.disconnect", new { id });
        await db.SaveChangesAsync(ct);
        return new { removed = true };
    }

    private async Task VerifyLocal(Dictionary<string, long> files, CancellationToken ct)
    {
        var root = config["Storage:Directory"] ?? Path.Combine(host.ContentRootPath, "storage");
        static ApiException Required() => new(409, "В хранилище остались используемые файлы. Сначала верните их на сервер.");
        foreach (var a in await db.Attachments.AsNoTracking().Select(a => new { a.StorageKey, a.Size }).ToListAsync(ct))
            if (files.ContainsKey("attachments/" + a.StorageKey) && !Local(a.StorageKey, a.Size)) throw Required();
        foreach (var (key, size) in files)
            if (Regex.IsMatch(key, @"\Aplugins/[a-z][a-z0-9-]{0,62}/[a-f0-9]{64}\z") && !Local(key, size))
                throw Required();
        bool Local(string key, long size)
        {
            var f = new FileInfo(Path.Combine(root, key));
            return f.Exists && f.Length == size && !f.Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        var images = db.Users.Where(u => u.AvatarVersion != null && u.AvatarData == null)
            .Select(u => new { Kind = "user", u.Id, Version = u.AvatarVersion!.Value })
            .Concat(db.Spaces.Where(s => s.AvatarVersion != null && s.AvatarData == null)
                .Select(s => new { Kind = "space", s.Id, Version = s.AvatarVersion!.Value }))
            .Concat(db.Users.Where(u => u.BannerImageVersion != null && !db.UserProfileBanners.Any(b => b.UserId == u.Id))
                .Select(u => new { Kind = "banner", u.Id, Version = u.BannerImageVersion!.Value }));
        foreach (var i in await images.ToListAsync(ct))
            if (files.ContainsKey(FileStoragePool.ImageKey(i.Kind, i.Id, i.Version))) throw Required();
    }
}
