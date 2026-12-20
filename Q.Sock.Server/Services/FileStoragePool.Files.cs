using Q.Sock.Server.Data;
using Microsoft.EntityFrameworkCore;

namespace Q.Sock.Server.Services;

public sealed partial class FileStoragePool : IDisposable
{
    internal const string LocalFilesKey = "storage.localFiles";

    internal async Task<bool> WritesRemote(ChatDbContext db, CancellationToken cancellation = default) =>
        Enabled && (Managed ? Nodes.Any(n => n.Options.Priority > 0) : !await LegacyLocal(db, cancellation));

    private static Task<bool> LegacyLocal(ChatDbContext db, CancellationToken ct) =>
        db.Settings.AsNoTracking().AnyAsync(row => row.Id == LocalFilesKey && row.Json == "true", ct);

    private IRemoteFileStore BackupStore => Nodes.FirstOrDefault(n => n.Options.Id == "legacy")?.Store ?? throw Unavailable();

    internal Task PutBackup(int slot, Stream source, CancellationToken cancellation) =>
        BackupStore.Put($"backups/chat-{slot}.db", source, "application/vnd.sqlite3", cancellation);

    internal Task<StoredObject?> OpenBackup(int slot, CancellationToken cancellation) =>
        BackupStore.Read($"backups/chat-{slot}.db", cancellation);

    public async Task PutAttachment(string key, Stream source, CancellationToken cancellation)
    {
        await Put("attachments/" + key, source, "application/octet-stream", cancellation);
    }

    public async Task PutImage(string kind, Guid id, Guid version, byte[] data, CancellationToken cancellation)
    {
        using var source = new MemoryStream(data, writable: false);
        await Put(ImageKey(kind, id, version), source, "image/png", cancellation);
    }

    public async Task<byte[]?> ReadImage(string kind, Guid id, Guid version, CancellationToken cancellation)
    {
        using var response = await Open(ImageKey(kind, id, version), cancellation);
        if (response is null) return null;
        using var result = new MemoryStream();
        await response.ResponseStream.CopyToAsync(result, cancellation);
        if (result.Length != response.ContentLength)
            throw new ApiException(503, "Изображение загружено не полностью.");
        return result.ToArray();
    }

    internal static string ImageKey(string kind, Guid id, Guid version) => $"images/{kind}/{id:N}/{version:N}";

    internal Task PutPluginFile(string key, Stream content, CancellationToken token) =>
        Put(key, content, "application/octet-stream", token);

    internal Task<StoredObject?> OpenPluginFile(string key, CancellationToken token) => Open(key, token);

    internal Task<StoredObject?> OpenAttachment(string key, CancellationToken cancellation) =>
        Open("attachments/" + key, cancellation);

    internal async Task<int> MovePlugins(string root, bool local, int limit, CancellationToken token)
    {
        int count = 0;
        var dir = Path.Combine(root, "plugins");
        bool valid(string key) => System.Text.RegularExpressions.Regex.IsMatch(key, @"\Aplugins/[a-z][a-z0-9-]{0,62}/[a-f0-9]{64}\z");
        async Task Verify(Stream data, string key)
        {
            var hash = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(data, token));
            if (!key.EndsWith("/" + hash, StringComparison.Ordinal)) throw new ApiException(409, "Неверная копия файла плагина.");
        }
        if (Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
            throw new ApiException(409, "Каталог плагинов не должен быть ссылкой.");
        if (!local)
        {
            if (!Directory.Exists(dir)) return 0;
            foreach (var file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                var key = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (!valid(key)) continue;
                await using (var stream = File.OpenRead(file))
                {
                    await Verify(stream, key);
                    stream.Position = 0;
                    await PutPluginFile(key, stream, token);
                    using var copy = await OpenPluginFile(key, token) ?? throw Unavailable();
                    await Verify(copy.ResponseStream, key);
                }
                File.Delete(file);
                if (++count >= limit) break;
            }
            return count;
        }
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

        foreach (var node in Nodes)
        {
            var files = await node.Refresh(token);
            foreach (var key in files.Keys)
            {
                if (!valid(key)) continue;
                var path = Path.Combine(root, key);
                var folder = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new ApiException(409, "Недопустимая ссылка.");
                if (File.Exists(path)) continue;
                using var remote = await node.Store.Read(key, token) ?? throw Unavailable();
                var tmp = path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    await using (var output = File.Open(tmp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    {
                        await remote.ResponseStream.CopyToAsync(output, token);
                        output.Position = 0;
                        await Verify(output, key);
                    }
                    File.Move(tmp, path);
                }
                finally { File.Delete(tmp); }
                if (++count >= limit) return count;
            }

        }
        return count;
    }

    private static ApiException Unavailable() => new(503, "Объектное хранилище недоступно.");
}
