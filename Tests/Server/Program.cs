using System.Security.Cryptography;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Q.Sock.Server.Data;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Plugins.Moodle;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Server;

internal static class Program
{
    private static async Task Main()
    {
        BrowserPushInput();
        PushAndTurnInput();
        await Check("access, idempotent messages, attachments and history", Messages);
        await Check("call lifetime and permissions", Calls);
        await Check("LiveKit media token authorization and grants", LiveKitTokens);
        await Check("device sessions and refresh token rotation", Sessions);
        await Check("single-use launch codes", Launch);
        await Check("Moodle connector signatures and replay rejection", MoodleRequests);
        await Check("Moodle course synchronization and access removal", MoodleCourses);
    }

    private static void PushAndTurnInput()
    {
        var settings = new AndroidPushSettings(new string('x', 64) + ":device_token-1", Guid.NewGuid(), true, false, [], []);
        Require(AndroidPushService.Validate(settings), "Подписка Android должна приниматься.");
        Require(!AndroidPushService.Validate(settings with { Token = "https://example.org/push" }), "URL не является токеном FCM.");
        Require(!AndroidPushService.Validate(settings with { Key = Guid.Empty }), "Нужен ключ установки.");
        Require(!AndroidPushService.Validate(settings with { MutedChats = new Guid[501] }), "Список ограничен.");

        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var user = Guid.Parse("813a2a12-1847-4419-a49c-fe170f059026");
        const string secret = "local-testing-only";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WebRtc:Turn:Urls:0"] = "turn:localhost:3478?transport=tcp",
            ["WebRtc:Turn:Secret"] = secret,
        }).Build();
        var entry = TurnCredentials.Create(config, user, now)!;
        Require(entry.Username == "1800043200:813a2a1218474419a49cfe170f059026", "TURN username contains expiry and user ID.");
        var signature = HMACSHA1.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(entry.Username!));
        Require(entry.Credential == Convert.ToBase64String(signature), "TURN password uses coturn REST authentication.");
        Require(TurnCredentials.Create(new ConfigurationBuilder().Build(), user, now) is null, "TURN is optional.");
        Console.WriteLine("PASS: Android push subscription and short-lived TURN credentials.");
    }

    private static void BrowserPushInput()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(false).Q;
        var publicKey = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode([4, ..point.X!, ..point.Y!]);
        var secret = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var request = new BrowserPushSettings("https://fcm.googleapis.com/fcm/send/a", publicKey, secret, true, [], []);
        Require(BrowserPushService.Validate(request), "Подписка с настоящим ключом P-256 должна приниматься.");
        Require(!BrowserPushService.Validate(request with { P256dh = new string('A', 87) }),
            "Некорректная точка кривой отклоняется.");
        foreach (var endpoint in new[] {
            "http://fcm.googleapis.com/fcm/send/a", "https://127.0.0.1/push",
            "https://fcm.googleapis.com.example.test/push", "https://fcm.googleapis.com:444/push",
            "https://127.0.0.1@fcm.googleapis.com/push", "https://fcm.googleapis.com/push#fragment",
        })
            Require(!BrowserPushService.Validate(request with { Endpoint = endpoint }), "Произвольный адрес доставки отклоняется.");
        Console.WriteLine("PASS: browser push endpoint and subscription validation.");
    }

    private static async Task Check(string name, Func<ServerFixture, Task> action)
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        await action(fixture);
        Console.WriteLine($"PASS: {name}.");
    }

    private static async Task Messages(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var messages = fixture.Get<MessengerService>();
        var access = fixture.Get<AccessService>();
        var owner = await fixture.AddUser("owner");
        var guest = await fixture.AddUser("guest");
        var outsider = await fixture.AddUser("outsider");
        var chat = await fixture.AddChat(owner, guest);
        var other = await fixture.AddChat(owner, guest);
        var file = Guid.NewGuid();
        db.Attachments.Add(new() { Id = file, ChatId = chat, UploadedBy = owner.Id, Name = "demo.txt", Size = 42 });
        await db.SaveChangesAsync();
        await Status(403, () => messages.History(chat, outsider.Id));
        await Status(403, () => access.ManageChat(chat, guest.Id));
        await Status(400, () => messages.Send(chat, guest.Id, new() { ClientOperationId = Guid.NewGuid(), AttachmentIds = [file] }));
        await Status(400, () => messages.Send(chat, owner.Id, new() { ClientOperationId = Guid.NewGuid(), Text = "  " }));

        var request = new SendMessageRequest { ClientOperationId = Guid.NewGuid(), Text = "  план занятия  ", AttachmentIds = [file, file] };
        var id = await messages.Send(chat, owner.Id, request);
        Require(await messages.Send(chat, owner.Id, request) == id, "Повтор операции должен вернуть тот же ID.");
        await Status(409, () => messages.Send(other, owner.Id, request));
        await Status(400, () => messages.Send(chat, owner.Id, new() { ClientOperationId = Guid.NewGuid(), AttachmentIds = [file] }));

        var history = await messages.History(chat, guest.Id, search: "план");
        Require(history.Length == 1 && history[0].Id == id && history[0].Text == "план занятия" &&
            history[0].Attachments.Single().Id == file, "Поиск должен вернуть исправленный текст и одно вложение.");
        Require((await messages.History(chat, guest.Id, offset: 1)).Length == 0, "Смещение должно исключить первую запись.");
        Require((await messages.History(chat, guest.Id, search: "другой запрос")).Length == 0, "Несовпадающие сообщения не должны попадать в выдачу.");
        var member = await db.ChatParticipants.FindAsync(chat, guest.Id) ?? throw new InvalidOperationException("Участник отсутствует.");
        member.CanWrite = false;
        await db.SaveChangesAsync();
        await Status(403, () => messages.Send(chat, guest.Id, new() { ClientOperationId = Guid.NewGuid(), Text = "blocked" }));
        Require((await messages.History(chat, guest.Id)).Length == 1, "Ограничение записи должно сохранять чтение.");
    }

    private static async Task Calls(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var calls = fixture.Get<CallService>();
        var presence = fixture.Get<CallPresence>();
        var owner = await fixture.AddUser("owner");
        var guest = await fixture.AddUser("guest");
        var chat = await fixture.AddChat(owner, guest);
        var call = await calls.Start(owner.Id, new() { ChatId = chat });
        Require((await calls.Start(owner.Id, new() { ChatId = chat })).Id == call.Id, "На чат нужен один активный звонок.");
        await calls.Join(call.Id, owner.Id, "owner-connection", Guid.NewGuid());
        await calls.Join(call.Id, guest.Id, "guest-connection", Guid.NewGuid());
        Require(presence.Peers.Count == 2, "Оба подключения должны попасть в звонок.");
        await Status(403, () => calls.End(call.Id, guest.Id));

        await calls.Leave("owner-connection");
        Require(await State() == "live", "Выход первого участника не должен завершать звонок.");
        await calls.Leave("guest-connection");
        await calls.Leave("guest-connection");
        db.ChangeTracker.Clear();
        Require(await State() == "ended" && presence.Peers.IsEmpty && presence.Policies.IsEmpty,
            "После выхода последнего участника звонок и его разрешения должны закрыться.");
        await Status(409, () => calls.Join(call.Id, guest.Id, "new-connection", Guid.NewGuid()));

        Task<string> State() => db.Calls.Where(item => item.Id == call.Id).Select(item => item.Status).SingleAsync();
    }

    private static async Task LiveKitTokens(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var calls = fixture.Get<CallService>();
        var owner = await fixture.AddUser("media-owner");
        var guest = await fixture.AddUser("media-guest");
        var chat = await fixture.AddChat(owner, guest);
        var call = await calls.Start(owner.Id, new() { ChatId = chat });
        var session = Guid.NewGuid();
        var controller = new CallsController(db, calls, fixture.Get<IConfiguration>(),
            fixture.Get<CallPresence>(), fixture.Get<LiveKitService>())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity([
                        new Claim(ClaimTypes.NameIdentifier, owner.Id.ToString()),
                        new Claim("sid", session.ToString()),
                    ], "fixture")),
                },
            },
        };

        await Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));
        await calls.Join(call.Id, owner.Id, "media-connection", session);
        var response = (OkObjectResult)await controller.MediaToken(call.Id, CancellationToken.None);
        using var data = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(response.Value));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(data.RootElement.GetProperty("Token").GetString());
        Require(jwt.Subject == $"{owner.Id:N}:{session:N}", "Токен привязан к пользователю и сеансу.");
        Require(jwt.ValidTo - jwt.ValidFrom <= TimeSpan.FromMinutes(2), "Токен должен быть короткоживущим.");
        await calls.Leave("media-connection", allowReconnect: true);
        await Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));
        await calls.Join(call.Id, owner.Id, "media-connection", session);
        Require(await controller.MediaToken(call.Id, CancellationToken.None) is OkObjectResult,
            "После переподключения тот же сеанс снова может получить медиатокен.");
        var member = await db.CallParticipants.FindAsync(call.Id, owner.Id);
        member!.Muted = true;
        member.CanShare = false;
        await db.SaveChangesAsync();
        response = (OkObjectResult)await controller.MediaToken(call.Id, CancellationToken.None);
        using var restricted = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(response.Value));
        var restrictedJwt = new JwtSecurityTokenHandler().ReadJwtToken(restricted.RootElement.GetProperty("Token").GetString());
        using var payload = System.Text.Json.JsonDocument.Parse(restrictedJwt.Payload.SerializeToJson());
        var grants = payload.RootElement.GetProperty("video");
        var sources = grants.GetProperty("canPublishSources").EnumerateArray().Select(value => value.GetString()).ToArray();
        Require(grants.GetProperty("roomJoin").GetBoolean() && sources.SequenceEqual(["camera"]),
            "Ограниченный участник может подключиться, но не публиковать микрофон и экран.");
        member.Removed = true;
        await db.SaveChangesAsync();
        await Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));
        await calls.Leave("media-connection");
    }

    private static async Task Sessions(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var tokens = fixture.Get<JwtTokenService>();
        var user = await fixture.AddUser("account");
        var first = await tokens.CreateSessionAsync(user, "device-1", "Desktop");
        var second = await tokens.CreateSessionAsync(user, "device-2", "Android");
        var saved = await db.DeviceSessions.AsNoTracking().SingleAsync(session => session.Id == first.SessionId);
        Require(saved.RefreshTokenHash == JwtTokenService.HashRefreshToken(first.RefreshToken) &&
            saved.RefreshTokenHash != first.RefreshToken, "В БД должен храниться хеш, а не токен.");
        var rotated = await tokens.RefreshSessionAsync(new() { SessionId = first.SessionId, RefreshToken = first.RefreshToken });
        Require(rotated is not null && rotated.SessionId == first.SessionId && rotated.RefreshToken != first.RefreshToken,
            "Обновление меняет токен и сохраняет ID устройства.");
        Require(await tokens.RefreshSessionAsync(new() { SessionId = first.SessionId, RefreshToken = first.RefreshToken }) is null,
            "Старый токен нельзя использовать повторно.");
        Require(await tokens.RefreshSessionAsync(new() { SessionId = second.SessionId, RefreshToken = rotated!.RefreshToken }) is null,
            "Новый токен нельзя использовать для другой сессии.");
        var signedInAgain = await tokens.CreateSessionAsync(user, "device-1", "Desktop");
        var active = await db.DeviceSessions.AsNoTracking().Where(session => session.RevokedAtUtc == null)
            .Select(session => session.Id).ToArrayAsync();
        Require(active.ToHashSet().SetEquals([second.SessionId, signedInAgain.SessionId]),
            "Повторный вход должен оставить только новый сеанс устройства.");
        Require(await tokens.RefreshSessionAsync(new() { SessionId = first.SessionId, RefreshToken = rotated!.RefreshToken }) is null,
            "Заменённый при повторном входе сеанс нельзя обновить.");
    }

    private static async Task Launch(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var payload = new LaunchPayload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var code = await LaunchCodes.Create(db, payload);
        var stored = await db.LaunchNonces.AsNoTracking().SingleAsync();
        Require(code.Length == 64 && stored.Id == "code:" + LaunchCodes.Hash(code) && !stored.Id.Contains(code),
            "Код входа должен храниться только в хешированном виде.");
        Require(await LaunchCodes.Consume(db, code) == payload, "Одноразовый вход должен вернуть исходные данные.");
        await Status(401, () => LaunchCodes.Consume(db, code));

        var expired = await LaunchCodes.Create(db, payload);
        await db.LaunchNonces.Where(row => row.Id == "code:" + LaunchCodes.Hash(expired))
            .ExecuteUpdateAsync(change => change.SetProperty(row => row.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        await Status(401, () => LaunchCodes.Consume(db, expired));
    }

    private static async Task MoodleRequests(ServerFixture fixture)
    {
        var connector = fixture.Get<MoodleService>();
        const string body = "{\"courseId\":42,\"subject\":\"student\"}";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = SignedRequest(now, body);
        await Status(401, () => connector.Verify(request, body + " "));
        await Status(401, () => connector.Verify(SignedRequest(now - 180, body), body));
        Require((await connector.Verify(request, body)).Id == "fixture", "Запрос с верной подписью должен пройти.");
        fixture.Get<ChatDbContext>().ChangeTracker.Clear();
        await Status(409, () => connector.Verify(request, body));
    }

    private static HttpRequest SignedRequest(long time, string body)
    {
        var request = new DefaultHttpContext().Request;
        request.Headers["X-QSock-Connection"] = "fixture";
        request.Headers["X-QSock-Time"] = time.ToString(System.Globalization.CultureInfo.InvariantCulture);
        request.Headers["X-QSock-Signature"] = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(ServerFixture.MoodleSecret), Encoding.UTF8.GetBytes($"{time}\n{body}"))
        );
        return request;
    }

    private static async Task MoodleCourses(ServerFixture fixture)
    {
        var db = fixture.Get<ChatDbContext>();
        var integration = fixture.Get<MoodleDbContext>();
        var connector = fixture.Get<MoodleService>();
        var connection = connector.Connection("fixture");
        var snapshot = new MoodleSnapshot
        {
            Users =
            [
                new() { Subject = "student", UserName = "student", IsStudent = true },
                new() { Subject = "teacher", UserName = "teacher" },
            ],
            Courses =
            [
                new()
                {
                    Id = 42,
                    Name = "Fixture course",
                    Members =
                    [
                        new() { Subject = "student", Role = "student", Groups = ["Group A"] },
                        new() { Subject = "teacher", Role = "teacher" },
                    ],
                },
            ],
        };
        await connector.Sync(connection, snapshot);
        var link = await integration.CourseLinks.AsNoTracking().SingleAsync();
        var student = await db.ExternalIdentities.Where(item => item.Subject == "student").Select(item => item.UserId).SingleAsync();
        var teacher = await db.ExternalIdentities.Where(item => item.Subject == "teacher").Select(item => item.UserId).SingleAsync();
        var guild = await db.Guilds.AsNoTracking().SingleAsync();
        var member = await db.GuildMembers.AsNoTracking().SingleAsync(item => item.UserId == student);
        Require(guild.Managed && guild.OwnerId == teacher && member.GroupsJson == "[\"Group A\"]" && member.Role == "student",
            "Преподаватель должен владеть пространством, а группы ученика должны сохраниться.");
        Require((await db.Chats.AsNoTracking().SingleAsync(item => item.Id == link.ChatId)).Type == "channel" &&
            (await db.Chats.AsNoTracking().SingleAsync(item => item.Id == link.RoomId)).Type == "room",
            "Для курса нужны текстовый канал и голосовая комната.");
        await fixture.Get<AccessService>().Chat(link.RoomId, student);

        snapshot.Courses[0].Name = "Renamed course";
        await connector.Sync(connection, snapshot);
        Require(await integration.CourseLinks.Select(item => item.Id).SingleAsync() == link.Id &&
            await db.Users.CountAsync() == 2 && await db.Guilds.Select(item => item.Name).SingleAsync() == "Renamed course",
            "Повтор импорта должен обновить существующий курс и сохранить привязки.");
        await connector.Sync(connection, new() { FullSnapshot = true });
        db.ChangeTracker.Clear();
        await Status(403, () => fixture.Get<AccessService>().Chat(link.RoomId, student));
        Require(await db.GuildMembers.CountAsync(item => item.Active) == 0, "Пропавший курс должен закрыть доступ участникам.");
    }

    private static async Task Status(int expected, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (ApiException exception) when (exception.Status == expected)
        {
            return;
        }
        throw new InvalidOperationException($"Ожидалась ошибка API {expected}.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
