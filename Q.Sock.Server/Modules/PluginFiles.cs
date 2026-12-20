using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules;

internal sealed class PluginFiles(AccessService access, IConfiguration config, IWebHostEnvironment host, S3AttachmentStorage s3, Q.Sock.Server.Data.ChatDbContext db) : IPluginFiles
{
    public async Task<int> MaxUploadMbAsync() => (await access.Policy()).MaxUploadMb;

    private static string Key(string module, string hash)
    {
        if (!Regex.IsMatch(module, @"\A[a-z][a-z0-9-]{0,62}\z") ||
            !Regex.IsMatch(hash, @"\A[a-f0-9]{64}\z")) throw new ArgumentException("Invalid object key");
        return $"plugins/{module}/{hash}";
    }

    private string Local(string key) => Path.Combine(config["Storage:Directory"] ??
        Path.Combine(host.ContentRootPath, "storage"), key);

    public async Task Store(string module, string sha256, Stream content, CancellationToken token)
    {
        var key = Key(module, sha256);
        if (!content.CanSeek || content.Position != 0 ||
            Convert.ToHexStringLower(await SHA256.HashDataAsync(content, token)) != sha256)
            throw new InvalidDataException("Invalid plugin data");
        content.Position = 0;
        using var gate = await StorageMutationGate.Enter(token);
        if (await s3.WritesRemote(db, token))
        {
            await s3.PutPluginFile(key, content, token);
            return;
        }
        var path = Local(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await content.CopyToAsync(file, token);
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }

    public Task<Stream?> OpenRead(string module, string sha256, long size, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var key = Key(module, sha256);
        var path = Local(key);
        Stream stream = File.Exists(path)
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 65536, true)
            : s3.OpenSeekable(key, size);
        return Task.FromResult<Stream?>(stream);
    }

    public async Task CopyTo(string module, string sha256, Stream destination, CancellationToken token)
    {
        var key = Key(module, sha256);
        var path = Local(key);
        if (File.Exists(path))
        {
            await using var file = File.OpenRead(path);
            await file.CopyToAsync(destination, token);
            return;
        }
        using var remote = await s3.OpenPluginFile(key, token)
            ?? throw new ApiException(404, "Файл модуля недоступен.");
        await remote.ResponseStream.CopyToAsync(destination, token);
    }
}
