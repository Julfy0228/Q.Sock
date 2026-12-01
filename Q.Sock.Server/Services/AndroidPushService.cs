using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;

namespace Q.Sock.Server.Services;

public sealed class AndroidPushService : BackgroundService
{
    private readonly IDbContextFactory<ChatDbContext> database;
    private readonly ILogger<AndroidPushService> log;
    private readonly IDataProtector protector;
    private readonly string directory;
    private readonly FirebaseApp? app;
    private readonly ConcurrentDictionary<Guid, Subscription> subscriptions = new();
    private readonly object storage = new();
    private readonly Channel<Alert> pending = Channel.CreateBounded<Alert>(
        new BoundedChannelOptions(256) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });

    public AndroidPushService(IDbContextFactory<ChatDbContext> database, ILogger<AndroidPushService> log,
        IConfiguration config, IWebHostEnvironment host, IDataProtectionProvider protection)
    {
        this.database = database;
        this.log = log;
        protector = protection.CreateProtector("Q.Sock.AndroidPush.v1");
        directory = Path.Combine(config["State:Directory"] ?? Path.Combine(host.ContentRootPath, "state"), "android-push");
        var project = config["AndroidPush:ProjectId"];
        if (string.IsNullOrWhiteSpace(project))
            return;

        try
        {
            app = FirebaseApp.Create(new AppOptions
            {
                ProjectId = project,
                Credential = GoogleCredential.GetApplicationDefault(),
            }, Guid.NewGuid().ToString("N"));
        }
        catch (Exception error) when (error is FileNotFoundException or InvalidOperationException or ArgumentException)
        {
            log.LogWarning("Не удалось настроить FCM ({ErrorType}).", error.GetType().Name);
            return;
        }
        ProjectId = project;
        Directory.CreateDirectory(directory);
        foreach (var path in Directory.EnumerateFiles(directory, "*.subscription"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var sessionId))
                continue;
            try
            {
                var value = JsonSerializer.Deserialize<Subscription>(protector.Unprotect(File.ReadAllText(path)));
                if (value is not null && Validate(value.Settings))
                    subscriptions.TryAdd(sessionId, value);
            }
            catch (Exception error) when (error is JsonException or CryptographicException or IOException)
            {
                log.LogWarning("Не удалось прочитать подписку FCM.");
            }
        }
    }

    public string? ProjectId { get; }

    public static bool Validate(AndroidPushSettings settings) =>
        settings.Token is { Length: >= 32 and <= 4096 } && settings.Token.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '-' or '_') &&
        settings.Key != Guid.Empty && settings.MutedChats is { Length: <= 500 } && settings.MutedSpaces is { Length: <= 500 };

    public void Subscribe(Guid sessionId, Guid userId, AndroidPushSettings settings)
    {
        lock (storage)
        {
            var subscription = new Subscription(userId, settings);
            var path = SubscriptionFile(sessionId);
            File.WriteAllText(path + ".tmp", protector.Protect(JsonSerializer.Serialize(subscription)));
            File.Move(path + ".tmp", path, overwrite: true);
            subscriptions[sessionId] = subscription;
        }
    }

    public void Unsubscribe(Guid sessionId) => Remove(sessionId, null);

    private void Remove(Guid sessionId, Subscription? expected)
    {
        lock (storage)
        {
            if (!subscriptions.TryGetValue(sessionId, out var current) || expected is not null && current != expected)
                return;
            File.Delete(SubscriptionFile(sessionId));
            subscriptions.TryRemove(sessionId, out _);
        }
    }

    private string SubscriptionFile(Guid sessionId) => Path.Combine(directory, sessionId.ToString("N") + ".subscription");

    public void QueueMessage(Guid chatId, Guid? guildId, Guid senderId, Guid messageId) =>
        Queue(new("message", chatId, guildId, senderId, messageId, null, null));

    public void QueueCall(string kind, Guid chatId, Guid callId, Guid[] recipients) =>
        Queue(new(kind, chatId, null, null, callId, callId, recipients));

    private void Queue(Alert alert)
    {
        if (app is not null && !subscriptions.IsEmpty && (alert.Recipients is null || alert.Recipients.Length > 0))
            pending.Writer.TryWrite(alert);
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
                log.LogWarning("Ошибка обработки FCM ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    private async Task Deliver(Alert alert, CancellationToken token)
    {
        var ids = subscriptions.Keys.ToArray();
        await using var db = await database.CreateDbContextAsync(token);
        var now = DateTime.UtcNow;
        if (alert.Kind == "incoming" && !await db.Calls.AsNoTracking().AnyAsync(call => call.Id == alert.Id && call.Status == "live", token))
            return;
        var active = await db.DeviceSessions.AsNoTracking()
            .Where(session => ids.Contains(session.Id) && session.RevokedAtUtc == null && session.ExpiresAtUtc > now)
            .Select(session => new
            {
                session.Id,
                session.UserId,
                Deliver = db.Users.Any(user => user.Id == session.UserId && !user.IsSuspended) &&
                    db.ChatParticipants.Any(member => member.ChatId == alert.ChatId &&
                        member.UserId == session.UserId && member.Active &&
                        (alert.CallId == null || member.CanConnect)),
            }).ToDictionaryAsync(session => session.Id, token);
        var messaging = FirebaseMessaging.GetMessaging(app!);
        foreach (var id in ids)
        {
            if (!subscriptions.TryGetValue(id, out var subscription))
                continue;
            if (!active.TryGetValue(id, out var device))
            {
                Remove(id, subscription);
                continue;
            }
            var settings = subscription.Settings;
            if (device.UserId != subscription.UserId || !device.Deliver || device.UserId == alert.SenderId ||
                (alert.Recipients is { } recipients && !recipients.Contains(device.UserId)))
                continue;
            if (alert.Kind == "message" && (!settings.Messages || settings.MutedChats.Contains(alert.ChatId) ||
                alert.GuildId is Guid guild && settings.MutedSpaces.Contains(guild)))
                continue;
            if (alert.Kind != "message" && alert.Kind != "dismiss" && !settings.Calls)
                continue;

            var data = new Dictionary<string, string>
            {
                ["kind"] = alert.Kind,
                ["chatId"] = alert.ChatId.ToString("D"),
                ["sessionId"] = id.ToString("D"),
                ["key"] = settings.Key.ToString("D"),
                ["id"] = alert.Id.ToString("D"),
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                await messaging.SendAsync(new Message
                {
                    Token = settings.Token,
                    Data = data,
                    Android = new AndroidConfig
                    {
                        Priority = alert.Kind == "dismiss" ? Priority.Normal : Priority.High,
                        TimeToLive = alert.Kind == "incoming" ? TimeSpan.FromSeconds(30) : TimeSpan.FromMinutes(5),
                    },
                }, timeout.Token);
            }
            catch (FirebaseMessagingException error) when (error.MessagingErrorCode is MessagingErrorCode.Unregistered or MessagingErrorCode.SenderIdMismatch)
            {
                Remove(id, subscription);
            }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                log.LogDebug("FCM для устройства недоступен ({ErrorType}).", error.GetType().Name);
            }
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        app?.Delete();
    }

    private sealed record Subscription(Guid UserId, AndroidPushSettings Settings);
    private sealed record Alert(string Kind, Guid ChatId, Guid? GuildId, Guid? SenderId, Guid Id, Guid? CallId, Guid[]? Recipients);
}

public sealed record AndroidPushSettings(string Token, Guid Key, bool Messages, bool Calls, Guid[] MutedChats, Guid[] MutedSpaces);
