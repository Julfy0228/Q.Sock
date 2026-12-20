using Microsoft.Extensions.Caching.Memory;
using System.Net;
using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Q.Sock.Server.Services;

internal sealed class S3FileStore : IRemoteFileStore
{
    private readonly IAmazonS3? client;
    private readonly string? bucket;
    private readonly bool useFullRange;
    private readonly bool useChunkedEncoding = true;
    private readonly string prefix = "";

    public S3FileStore(IConfiguration configuration)
    {
        bucket = configuration["Storage:S3:Bucket"];
        if (string.IsNullOrWhiteSpace(bucket)) throw new InvalidOperationException("Storage:S3:Bucket is required.");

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

    internal S3FileStore(IAmazonS3 client, string bucket, bool useFullRange = false)
    {
        this.useFullRange = useFullRange;
        this.client = client;
        this.bucket = bucket;
    }

    private readonly Microsoft.Extensions.Caching.Memory.MemoryCache chunks = new(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions { SizeLimit = 64 * 1024 * 1024 });

    public Stream OpenSeekable(string key, long length)
    {
        if (client == null) throw Unavailable();
        return new ObjectStream(length, async (start, count, ct) =>
        {
            var id = (key, length, start);
            if (chunks.TryGetValue(id, out byte[]? cached) && cached != null) return cached;
            using var response = await client.GetObjectAsync(new GetObjectRequest
            {
                BucketName = bucket,
                Key = prefix + key,
                ByteRange = new ByteRange(start, start + count - 1)
            }, ct);
            if (response.HttpStatusCode != HttpStatusCode.PartialContent && start != 0)
                throw Unavailable();
            var data = new byte[count];
            await response.ResponseStream.ReadExactlyAsync(data, ct);
            chunks.Set(id, data, new Microsoft.Extensions.Caching.Memory.MemoryCacheEntryOptions
            {
                Size = count,
                SlidingExpiration = TimeSpan.FromMinutes(10)
            });
            return data;
        });
    }

    public async Task Put(string key, Stream source, string contentType, CancellationToken cancellation)
    {
        try
        {
            await client!.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = prefix + key,
                InputStream = source,
                ContentType = contentType,
                AutoCloseStream = false,
                UseChunkEncoding = useChunkedEncoding,
            }, cancellation);
        }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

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
                    BucketName = bucket,
                    Key = prefix + key,
                    ByteRange = new ByteRange("bytes=0-")
                }, cancellation);
            return await client.GetObjectAsync(bucket, prefix + key, cancellation);
        }
        catch (AmazonS3Exception failure) when (failure.StatusCode == HttpStatusCode.NotFound && failure.ErrorCode != "NoSuchBucket")
        { return null; }
        catch (AmazonServiceException) { throw Unavailable(); }
    }

    public async Task<long?> Size(string key, CancellationToken cancellation)
    {
        if (client is null) return null;
        try
        {
            var response = await client.GetObjectMetadataAsync(bucket, prefix + key, cancellation);
            return response.ContentLength;
        }
        catch (AmazonS3Exception failure) when (failure.StatusCode == HttpStatusCode.NotFound && failure.ErrorCode != "NoSuchBucket")
        { return null; }
        catch (AmazonServiceException) { throw Unavailable(); }
    }


    public async Task<StoredObject?> Read(string key, CancellationToken token)
    {
        var response = await Open(key, token);
        return response == null ? null : new StoredObject(response.ResponseStream, response.ContentLength, response);
    }

    public async Task<Dictionary<string, long>> Inventory(CancellationToken token)
    {
        var files = new Dictionary<string, long>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            var page = await client!.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = bucket,
                Prefix = prefix,
                ContinuationToken = cursor
            }, token);
            foreach (var item in page.S3Objects ?? [])
                if (item.Key.StartsWith(prefix, StringComparison.Ordinal))
                    files[item.Key[prefix.Length..]] = item.Size ?? 0;
            cursor = page.NextContinuationToken;
        } while (!string.IsNullOrEmpty(cursor));
        return files;
    }

    private static ApiException Unavailable() => new(503, "Объектное хранилище недоступно.");

    public void Dispose() { chunks.Dispose(); client?.Dispose(); }
}
