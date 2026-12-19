using Microsoft.Extensions.Caching.Memory;
using System.Net;
using Q.Sock.Server.Data;
using Microsoft.EntityFrameworkCore;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Q.Sock.Server.Services;

public sealed class S3AttachmentStorage : IDisposable
{
    private readonly IAmazonS3? client;
    private readonly string? bucket;
    private readonly bool useFullRange;
    private readonly bool useChunkedEncoding = true;
    private readonly string prefix = "";

    public S3AttachmentStorage(IConfiguration configuration)
    {
        bucket = configuration["Storage:S3:Bucket"];
        if (string.IsNullOrWhiteSpace(bucket)) return;

        var region = configuration["Storage:S3:Region"] ?? "us-east-1";
        var endpoint = configuration["Storage:S3:Endpoint"];
        var config = string.IsNullOrWhiteSpace(endpoint)
            ? new AmazonS3Config { RegionEndpoint = RegionEndpoint.GetBySystemName(region) }
            : new AmazonS3Config { ServiceURL = endpoint, AuthenticationRegion = region, ForcePathStyle = true };
        if (Uri.TryCreate(endpoint, UriKind.Absolute, out var service) &&
            (service.IdnHost == "s3.hf.co" || service.IdnHost.EndsWith(".s3.hf.co", StringComparison.Ordinal)))
        {
            config.RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED;
            config.ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED;
            useChunkedEncoding = false;
            useFullRange = true;
        }
        var access = configuration["Storage:S3:AccessKey"];
        var secret = configuration["Storage:S3:SecretKey"];
        if (string.IsNullOrWhiteSpace(access) != string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("Both Storage:S3 access keys must be configured together.");
        client = string.IsNullOrWhiteSpace(access) ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(access, secret), config);
        prefix = (configuration["Storage:S3:Prefix"] ?? "qsock").Trim('/');
        if (prefix.Length != 0) prefix += "/";
    }

    internal S3AttachmentStorage(IAmazonS3 client, string bucket, bool useFullRange = false)
    {
        this.useFullRange = useFullRange;
        this.client = client;
        this.bucket = bucket;
    }

    public bool Enabled => client is not null;
    internal const string LocalFilesKey = "storage.localFiles";

    internal async Task<bool> WritesRemote(ChatDbContext db, CancellationToken cancellation = default) =>
        Enabled && !await db.Settings.AsNoTracking().AnyAsync(row =>
            row.Id == LocalFilesKey && row.Json == "true", cancellation);

    internal Task PutBackup(int slot, Stream source, CancellationToken cancellation) =>
        Put($"backups/chat-{slot}.db", source, "application/vnd.sqlite3", cancellation);

    internal Task<GetObjectResponse?> OpenBackup(int slot, CancellationToken cancellation) =>
        Open($"backups/chat-{slot}.db", cancellation);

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

    private static string ImageKey(string kind, Guid id, Guid version) => $"images/{kind}/{id:N}/{version:N}";

    internal Task PutPluginFile(string key, Stream content, CancellationToken token) =>
        Put(key, content, "application/octet-stream", token);

    private readonly Microsoft.Extensions.Caching.Memory.MemoryCache chunks = new(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions { SizeLimit = 64 * 1024 * 1024 });

    internal Stream OpenSeekable(string key, long length)
    {
        if (client == null) throw Unavailable();
        return new ObjectStream(length, async (start, count, ct) =>
        {
            var id = (key, length, start);
            if (chunks.TryGetValue(id, out byte[]? cached) && cached != null) return cached;
            using var response = await client.GetObjectAsync(new GetObjectRequest {
                BucketName = bucket, Key = prefix + key, ByteRange = new ByteRange(start, start + count - 1)
            }, ct);
            if (response.HttpStatusCode != HttpStatusCode.PartialContent && start != 0)
                throw Unavailable();
            var data = new byte[count];
            await response.ResponseStream.ReadExactlyAsync(data, ct);
            chunks.Set(id, data, new Microsoft.Extensions.Caching.Memory.MemoryCacheEntryOptions {
                Size = count, SlidingExpiration = TimeSpan.FromMinutes(10)
            });
            return data;
        });
    }

    internal Task<GetObjectResponse?> OpenPluginFile(string key, CancellationToken token) => Open(key, token);

    private async Task Put(string key, Stream source, string contentType, CancellationToken cancellation)
    {
        try
        {
            await client!.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket, Key = prefix + key, InputStream = source,
                ContentType = contentType, AutoCloseStream = false, UseChunkEncoding = useChunkedEncoding,
            }, cancellation);
        }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

    public Task<GetObjectResponse?> OpenAttachment(string key, CancellationToken cancellation) =>
        Open("attachments/" + key, cancellation);

    private async Task<GetObjectResponse?> Open(string key, CancellationToken cancellation)
    {
        if (client is null) return null;
        try
        {
            // HF Xet ETags need not be MD5. Request the entire range so the SDK
            // doesn't treat an opaque object identifier as a content checksum.
            if (useFullRange)
                return await client.GetObjectAsync(new GetObjectRequest
                {
                    BucketName = bucket, Key = prefix + key, ByteRange = new ByteRange("bytes=0-")
                }, cancellation);
            return await client.GetObjectAsync(bucket, prefix + key, cancellation);
        }
        catch (AmazonS3Exception failure) when (failure.StatusCode == HttpStatusCode.NotFound && failure.ErrorCode != "NoSuchBucket")
        { return null; }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

    public async Task<long?> AttachmentSize(string key, CancellationToken cancellation)
    {
        if (client is null) return null;
        try
        {
            var response = await client.GetObjectMetadataAsync(bucket, prefix + "attachments/" + key, cancellation);
            return response.ContentLength;
        }
        catch (AmazonS3Exception failure) when (failure.StatusCode == HttpStatusCode.NotFound && failure.ErrorCode != "NoSuchBucket")
        { return null; }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

    internal async Task Probe(CancellationToken token)
    {
        if (client == null) throw new ApiException(400,"Укажите бакет.");
        await client.ListObjectsV2Async(new ListObjectsV2Request { BucketName=bucket, Prefix=prefix, MaxKeys=1 },token);
    }

    internal async Task<int> MovePlugins(string root,bool local,int limit,CancellationToken token)
    {
        int count=0;
        var dir=Path.Combine(root,"plugins");
        bool valid(string key)=>System.Text.RegularExpressions.Regex.IsMatch(key,@"\Aplugins/[a-z][a-z0-9-]{0,62}/[a-f0-9]{64}\z");
        async Task Verify(Stream data,string key)
        {
            var hash=Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(data,token));
            if(!key.EndsWith("/"+hash,StringComparison.Ordinal)) throw new ApiException(409,"Неверная копия файла плагина.");
        }
        if(Directory.Exists(dir) && File.GetAttributes(dir).HasFlag(FileAttributes.ReparsePoint))
            throw new ApiException(409,"Каталог плагинов не должен быть ссылкой.");
        if(!local)
        {
            if(!Directory.Exists(dir)) return 0;
            foreach(var file in Directory.EnumerateFiles(dir,"*",new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=1,AttributesToSkip=FileAttributes.ReparsePoint}))
            {
                var key=Path.GetRelativePath(root,file).Replace('\\','/');
                if(!valid(key)) continue;
                await using(var stream=File.OpenRead(file))
                {
                    await Verify(stream,key);
                    stream.Position=0;
                    await PutPluginFile(key,stream,token);
                    using var copy=await OpenPluginFile(key,token)??throw Unavailable();
                    await Verify(copy.ResponseStream,key);
                }
                File.Delete(file);
                if(++count>=limit) break;
            }
            return count;
        }
        if(!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        string? cursor=null;
        do
        {
            var batch=await client!.ListObjectsV2Async(new ListObjectsV2Request{
                BucketName=bucket,Prefix=prefix+"plugins/",ContinuationToken=cursor},token);
            foreach(var item in batch.S3Objects??[])
            {
                if(!item.Key.StartsWith(prefix,StringComparison.Ordinal))continue;
                var key=item.Key[prefix.Length..];
                if(!valid(key))continue;
                var path=Path.Combine(root,key);
                var folder=Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if(folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new ApiException(409,"Недопустимая ссылка.");
                if(File.Exists(path)) continue;
                using var remote=await OpenPluginFile(key,token)??throw Unavailable();
                var tmp=path+"."+Guid.NewGuid().ToString("N");
                try{
                    await using(var output=File.Open(tmp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None)){
                        await remote.ResponseStream.CopyToAsync(output,token);
                        output.Position=0;
                        await Verify(output,key);
                    }
                    File.Move(tmp,path);
                } finally {File.Delete(tmp);}
                if(++count>=limit)return count;
            }
            cursor=batch.NextContinuationToken;
        }while(cursor!=null);
        return count;
    }

    private static ApiException Unavailable() => new(503, "Объектное хранилище недоступно.");

    public void Dispose() { chunks.Dispose(); client?.Dispose(); }
}
