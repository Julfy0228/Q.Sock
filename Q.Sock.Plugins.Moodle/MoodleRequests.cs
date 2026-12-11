using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules.Moodle;

internal sealed record MoodleOptions(string SiteId, byte[] SharedSecret);
internal sealed record MoodleSync(string? SiteId, string? CourseId, string? Name, MoodleMember?[]? Members,
    MoodleGroup[]? Groups = null);
internal sealed record MoodleMember(string? Id, string? Login, string? DisplayName, string? Role);
internal sealed record MoodleLaunch(string? SiteId, string? CourseId, string? UserId, string? ActivityId, string? ActivityName);

internal sealed class MoodleRequests(MoodleDbContext db, MoodleOptions options, TimeProvider clock)
{
    private const int ClockSkewSeconds = 120;
    private const int MaximumBodyBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal async Task<T> Read<T>(HttpRequest request, CancellationToken token) where T : class
    {
        var timestamp = request.Headers["X-QSock-Timestamp"].ToString();
        var nonce = request.Headers["X-QSock-Nonce"].ToString();
        var signature = request.Headers["X-QSock-Signature"].ToString();
        var now = clock.GetUtcNow();
        var unixNow = now.ToUnixTimeSeconds();
        if (!long.TryParse(timestamp, System.Globalization.NumberStyles.None, null, out var seconds)
            || seconds < unixNow - ClockSkewSeconds || seconds > unixNow + ClockSkewSeconds
            || nonce.Length != 32 || !nonce.All(char.IsAsciiHexDigitLower)
            || signature.Length != 64 || !signature.All(char.IsAsciiHexDigitLower))
            throw InvalidSignature();

        if (!request.HasJsonContentType())
            throw new ApiException(415, "Ожидается JSON.");
        if (request.ContentLength > MaximumBodyBytes)
            throw BodyTooLarge();

        var limit = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false })
            limit.MaxRequestBodySize = MaximumBodyBytes;
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > MaximumBodyBytes)
                throw BodyTooLarge();
            buffer.Write(chunk, 0, read);
        }

        return await ReadVerifiedBody<T>(request, buffer, timestamp, nonce, signature, now, seconds, token);
    }

    private async Task<T> ReadVerifiedBody<T>(HttpRequest request, MemoryStream buffer,
        string timestamp, string nonce, string signature, DateTimeOffset now, long seconds, CancellationToken token)
        where T : class
    {
        // Verify the exact UTF-8 bytes before deserializing.
        using var hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, options.SharedSecret);
        hmac.AppendData(Encoding.UTF8.GetBytes($"{timestamp}\n{nonce}\n{request.Path}\n"));
        var body = buffer.GetBuffer().AsSpan(0, (int)buffer.Length);
        hmac.AppendData(body);
        if (!CryptographicOperations.FixedTimeEquals(hmac.GetHashAndReset(), Convert.FromHexString(signature)))
            throw InvalidSignature();

        T? payload;
        try { payload = JsonSerializer.Deserialize<T>(body, JsonOptions); }
        catch (JsonException) { throw new ApiException(400, "Некорректный запрос Moodle."); }
        if (payload is null)
            throw new ApiException(400, "Некорректный запрос Moodle.");

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await db.MoodleRequestNonces.Where(entry => entry.ExpiresAtUtc <= now.UtcDateTime).ExecuteDeleteAsync(token);
        if (await db.MoodleRequestNonces.AnyAsync(entry => entry.Nonce == nonce, token))
            throw InvalidSignature();
        db.MoodleRequestNonces.Add(new()
        {
            Nonce = nonce,
            ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(seconds + ClockSkewSeconds + 1).UtcDateTime,
        });
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return payload;
    }

    private static ApiException InvalidSignature() => new(401, "Недействительная подпись запроса Moodle.");
    private static ApiException BodyTooLarge() => new(413, "Список Moodle слишком большой.");
}
