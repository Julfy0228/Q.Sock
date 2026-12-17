using System.Net;
using System.Text;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Q.Sock.Server.Services;

public sealed class S3AttachmentStorage : IDisposable
{
    private readonly IAmazonS3? client;
    private readonly string? bucket;
    private readonly string prefix = "";

    public S3AttachmentStorage(IConfiguration configuration)
    {
        bucket = configuration["Storage:S3:Bucket"];
        if (string.IsNullOrWhiteSpace(bucket)) return;
        StoreMessageBodies = configuration.GetValue<bool>("Storage:S3:StoreMessageBodies");

        var region = configuration["Storage:S3:Region"] ?? "us-east-1";
        var endpoint = configuration["Storage:S3:Endpoint"];
        var config = string.IsNullOrWhiteSpace(endpoint)
            ? new AmazonS3Config { RegionEndpoint = RegionEndpoint.GetBySystemName(region) }
            : new AmazonS3Config { ServiceURL = endpoint, AuthenticationRegion = region, ForcePathStyle = true };
        var access = configuration["Storage:S3:AccessKey"];
        var secret = configuration["Storage:S3:SecretKey"];
        if (string.IsNullOrWhiteSpace(access) != string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("Both Storage:S3 access keys must be configured together.");
        client = string.IsNullOrWhiteSpace(access) ? new AmazonS3Client(config)
            : new AmazonS3Client(new BasicAWSCredentials(access, secret), config);
        prefix = (configuration["Storage:S3:Prefix"] ?? "qsock").Trim('/');
        if (prefix.Length != 0) prefix += "/";
    }

    internal S3AttachmentStorage(IAmazonS3 client, string bucket, bool storeMessageBodies = false)
    {
        this.client = client;
        this.bucket = bucket;
        StoreMessageBodies = storeMessageBodies;
    }

    public bool Enabled => client is not null;
    public bool StoreMessageBodies { get; }

    public async Task<Guid> PutMessage(Guid id, string text, CancellationToken cancellation)
    {
        var version = Guid.NewGuid();
        using var bytes = new MemoryStream(Encoding.UTF8.GetBytes(text), writable: false);
        await Put(MessageKey(id, version), bytes, "text/plain; charset=utf-8", cancellation);
        return version;
    }

    public async Task<string?> ReadMessage(Guid id, Guid version, CancellationToken cancellation)
    {
        using var response = await Open(MessageKey(id, version), cancellation);
        if (response is null) return null;
        if (response.ContentLength < 0 || response.ContentLength > 8000)
            throw new ApiException(503, "Некорректный размер сообщения в хранилище.");
        using var reader = new StreamReader(response.ResponseStream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        return await reader.ReadToEndAsync(cancellation);
    }

    private static string MessageKey(Guid id, Guid version) => $"messages/{id:N}/{version:N}.txt";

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
        return result.ToArray();
    }

    private static string ImageKey(string kind, Guid id, Guid version) => $"images/{kind}/{id:N}/{version:N}";

    private async Task Put(string key, Stream source, string contentType, CancellationToken cancellation)
    {
        try
        {
            await client!.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket, Key = prefix + key, InputStream = source,
                ContentType = contentType, AutoCloseStream = false,
            }, cancellation);
        }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

    public Task<GetObjectResponse?> OpenAttachment(string key, CancellationToken cancellation) =>
        Open("attachments/" + key, cancellation);

    private async Task<GetObjectResponse?> Open(string key, CancellationToken cancellation)
    {
        if (client is null) return null;
        try { return await client.GetObjectAsync(bucket, prefix + key, cancellation); }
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

    private static ApiException Unavailable() => new(503, "Объектное хранилище недоступно.");

    public void Dispose() => client?.Dispose();
}
