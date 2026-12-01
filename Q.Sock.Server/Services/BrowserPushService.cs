using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Services;

public sealed class BrowserPushService : BackgroundService
{
    private readonly IDbContextFactory<ChatDbContext> database;
    private readonly ILogger<BrowserPushService> log;
    private readonly IDataProtector protector;
    private readonly string directory;
    private readonly VapidKeys? keys;
    private readonly string? subject;
    private readonly PushServiceClient transport;
    private readonly ConcurrentDictionary<Guid, BrowserPushSettings> subscriptions = new();
    private readonly object fileLock = new();
    private readonly Channel<MessageAlert> pending = Channel.CreateBounded<MessageAlert>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });

    public BrowserPushService(IDbContextFactory<ChatDbContext> database, ILogger<BrowserPushService> log,
        IConfiguration configuration, IWebHostEnvironment host, IDataProtectionProvider protection,
        IHttpClientFactory clients)
    {
        this.database = database;
        this.log = log;
        protector = protection.CreateProtector("Q.Sock.BrowserPush.v1");
        directory = Path.Combine(configuration["State:Directory"] ?? Path.Combine(host.ContentRootPath, "state"), "browser-push");
        transport = new PushServiceClient(clients.CreateClient("BrowserPush")) { AutoRetryAfter = false };

        subject = configuration["WebPush:Subject"];
        if (!Uri.TryCreate(subject, UriKind.Absolute, out var address) || address.Scheme is not ("mailto" or "https"))
            return;

        Directory.CreateDirectory(directory);
        var keyFile = Path.Combine(directory, "vapid.key");
        if (File.Exists(keyFile))
            keys = Read<VapidKeys>(keyFile);
        else
        {
            using var generator = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var pair = generator.ExportParameters(true);
            keys = new(WebEncoders.Base64UrlEncode([4, ..pair.Q.X!, ..pair.Q.Y!]),
                WebEncoders.Base64UrlEncode(pair.D!));
            Write(keyFile, keys);
        }

        foreach (var file in Directory.EnumerateFiles(directory, "*.subscription"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "N", out var session))
                continue;
            try
            {
                var subscription = Read<BrowserPushSettings>(file);
                if (Validate(subscription))
                    subscriptions.TryAdd(session, subscription);
            }
            catch (Exception error) when (error is JsonException or CryptographicException)
            {
                log.LogWarning("Не удалось прочитать подписку Web Push для завершившейся установки браузера.");
            }
        }
    }

    public string? PublicKey => keys?.Public;
    public bool IsSubscribed(Guid session) => subscriptions.ContainsKey(session);

    public static bool IsPushEndpoint(string? endpoint)
    {
        if (endpoint is null or { Length: > 2048 } ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var url) ||
            url.Scheme != "https" || !url.IsDefaultPort || url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            return false;
        var host = url.IdnHost;
        return host is "fcm.googleapis.com" or "web.push.apple.com" ||
            host.EndsWith(".push.services.mozilla.com", StringComparison.Ordinal) ||
            host.EndsWith(".notify.windows.com", StringComparison.Ordinal);
    }

    public static bool Validate(BrowserPushSettings settings)
    {
        if (!IsPushEndpoint(settings.Endpoint) || settings.P256dh is not { Length: 87 } ||
            settings.Auth is not { Length: 22 } || settings.MutedChats is not { Length: <= 500 } ||
            settings.MutedSpaces is not { Length: <= 500 })
            return false;

        try
        {
            var publicKey = WebEncoders.Base64UrlDecode(settings.P256dh);
            if (publicKey.Length != 65 || publicKey[0] != 4 ||
                WebEncoders.Base64UrlDecode(settings.Auth).Length != 16)
                return false;
            using var key = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..] },
            });
            return true;
        }
        catch (Exception error) when (error is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public void Subscribe(Guid sessionId, Guid userId, BrowserPushSettings settings)
    {
        lock (fileLock)
        {
            var subscription = settings with { UserId = userId };
            Write(SubscriptionFile(sessionId), subscription);
            subscriptions[sessionId] = subscription;
            foreach (var old in subscriptions)
                if (old.Key != sessionId && old.Value.UserId == userId &&
                    old.Value.Endpoint == subscription.Endpoint)
                    Unsubscribe(old.Key, old.Value);
        }
    }

    public void Unsubscribe(Guid sessionId, BrowserPushSettings? expected = null)
    {
        lock (fileLock)
        {
            if (!subscriptions.TryGetValue(sessionId, out var current) || expected is not null && current != expected)
                return;
            File.Delete(SubscriptionFile(sessionId));
            subscriptions.TryRemove(sessionId, out _);
        }
    }

    public void QueueMessage(Guid chatId, Guid? guildId, Guid senderId, Guid messageId)
    {
        if (keys is not null && !subscriptions.IsEmpty)
            pending.Writer.TryWrite(new(chatId, guildId, senderId, messageId));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var alert in pending.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await Deliver(alert, stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning("Ошибка обработки Web Push ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    private async Task Deliver(MessageAlert alert, CancellationToken token)
    {
        var ids = subscriptions.Keys.ToArray();
        await using var db = await database.CreateDbContextAsync(token);
        var now = DateTime.UtcNow;
        var active = await db.DeviceSessions.AsNoTracking().Where(session =>
                ids.Contains(session.Id) && session.RevokedAtUtc == null && session.ExpiresAtUtc > now)
            .Select(session => new
            {
                session.Id,
                session.UserId,
                Deliver = session.UserId != alert.SenderId &&
                    db.Users.Any(user => user.Id == session.UserId && !user.IsSuspended) &&
                    db.ChatParticipants.Any(member => member.ChatId == alert.ChatId &&
                        member.UserId == session.UserId && member.Active),
            }).ToDictionaryAsync(session => session.Id, token);

        var delivered = new HashSet<(Guid UserId, string Endpoint)>();
        foreach (var id in ids)
        {
            if (!subscriptions.TryGetValue(id, out var settings))
                continue;
            if (!active.TryGetValue(id, out var device))
            {
                Unsubscribe(id, settings);
                continue;
            }
            if (device.UserId != settings.UserId || !device.Deliver || !settings.Messages ||
                settings.MutedChats.Contains(alert.ChatId) ||
                alert.GuildId is Guid guildId && settings.MutedSpaces.Contains(guildId) ||
                !delivered.Add((device.UserId, settings.Endpoint)))
                continue;

            using var auth = new VapidAuthentication(keys!.Public, keys.Private) { Subject = subject! };
            var subscription = new PushSubscription
            {
                Endpoint = settings.Endpoint,
                Keys = new Dictionary<string, string> { ["p256dh"] = settings.P256dh, ["auth"] = settings.Auth },
            };
            var payload = JsonSerializer.Serialize(new { chatId = alert.ChatId, userId = device.UserId, messageId = alert.MessageId });
            try
            {
                await transport.RequestPushMessageDeliveryAsync(subscription,
                    new PushMessage(payload) { TimeToLive = 300 }, auth, cancellationToken: token);
            }
            catch (PushServiceClientException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                Unsubscribe(id, settings);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                log.LogDebug("Web Push для устройства временно недоступен ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    private string SubscriptionFile(Guid session) => Path.Combine(directory, session.ToString("N") + ".subscription");

    private T Read<T>(string path) =>
        JsonSerializer.Deserialize<T>(protector.Unprotect(File.ReadAllText(path))) ?? throw new JsonException();

    private void Write<T>(string path, T value)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, protector.Protect(JsonSerializer.Serialize(value)));
        File.Move(temporary, path, overwrite: true);
    }

    private sealed record VapidKeys(string Public, string Private);
    private sealed record MessageAlert(Guid ChatId, Guid? GuildId, Guid SenderId, Guid MessageId);
}

public sealed record BrowserPushSettings(string Endpoint, string P256dh, string Auth, bool Messages,
    Guid[] MutedChats, Guid[] MutedSpaces)
{
    [System.Text.Json.Serialization.JsonInclude]
    internal Guid UserId { get; init; }
}
