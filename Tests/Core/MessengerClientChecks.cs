using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Q.Sock.Core;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Core;

internal static class MessengerClientChecks
{
    public static async Task Run()
    {
        await CheckAuthentication();
        await CheckRetry();
        await CheckDownloadLimit();
        Console.WriteLine("PASS: login and registration, token refresh, bounded retries, local API paths and attachment limits.");
    }

    private static async Task CheckAuthentication()
    {
        var session = Session("login");
        var requests = new List<string>();
        using var handler = new Handler(async (request, token) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            Check(request.Method == HttpMethod.Post && request.Headers.Authorization is null, "Вход должен быть публичным POST.");
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken: token);
            Check(payload.GetProperty("userName").GetString() == "tester", "Логин потерян в запросе.");
            Check(payload.GetProperty("deviceId").GetString() == "device-id", "Идентификатор устройства потерян в запросе.");
            return Reply(session);
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        var changes = new List<AuthResponse>();
        client.SessionChanged += changes.Add;
        await client.Login("tester", "local-fixture", "device-id", "Device");
        await client.Login("tester", "local-fixture", "device-id", "Device", register: true);
        Check(requests.SequenceEqual(["/api/auth/login", "/api/auth/register"]), "Вход и регистрация используют разные маршруты.");
        Check(changes.Count == 2 && client.Session?.SessionId == session.SessionId, "Изменение сессии должно сообщаться подписчикам.");

        foreach (var path in new[] { "//other.test/file", "/api/../file", "/\\other.test/file" })
            await Expect<ArgumentException>(() => client.PublicGet<JsonElement>(path));
        Check(requests.Count == 2, "Недопустимые локальные пути не должны доходить до HTTP.");
    }

    private static async Task CheckRetry()
    {
        var previous = Session("old");
        var updated = Session("new");
        var apiTokens = new List<string?>();
        var refreshes = 0;
        using var handler = new Handler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/auth/refresh")
            {
                refreshes++;
                var payload = await request.Content!.ReadFromJsonAsync<RefreshRequest>(cancellationToken: token);
                Check(payload?.SessionId == previous.SessionId && payload.RefreshToken == previous.RefreshToken,
                    "Обновление должно отправить данные текущей сессии.");
                return Reply(updated);
            }
            apiTokens.Add(request.Headers.Authorization?.Parameter);
            return apiTokens.Count == 2
                ? Reply(new { value = 42 })
                : Reply(new { error = "fixture unauthorized" }, HttpStatusCode.Unauthorized);
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(previous);
        var result = await client.Get<JsonElement>("api/me");
        Check(result.GetProperty("value").GetInt32() == 42 && refreshes == 1 &&
              apiTokens.SequenceEqual(["old", "new"]), "После 401 запрос должен повториться с обновлённым токеном.");

        client.Restore(previous);
        var error = await Expect<HttpRequestException>(() => client.Get<JsonElement>("api/me"));
        Check(error.StatusCode == HttpStatusCode.Unauthorized && error.Message == "fixture unauthorized",
            "После повторного 401 клиент должен вернуть ошибку сервера.");
        Check(refreshes == 2 && apiTokens.Count == 4, "Повторные ответы 401 не должны зациклить обновление.");
    }

    private static async Task CheckDownloadLimit()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var handler = new Handler((request, _) =>
        {
            HttpContent content = request.RequestUri!.AbsolutePath == "/stream"
                ? new StreamContent(new NonSeekableStream(bytes))
                : new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(Session("download"));
        Check((await client.DownloadLimited("stream", 4)).SequenceEqual(bytes), "Допустимый поток должен считываться целиком.");
        await Expect<InvalidDataException>(() => client.DownloadLimited("stream", 3));
        await Expect<InvalidDataException>(() => client.DownloadLimited("known-size", 3));
    }

    private static AuthResponse Session(string token) => new()
    {
        AccessToken = token,
        RefreshToken = token + "-refresh",
        ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
        SessionId = Guid.NewGuid(),
    };

    private static HttpResponseMessage Reply(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static async Task<T> Expect<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"Ожидалось исключение {typeof(T).Name}.");
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => send(request, cancellationToken);
    }

    private sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
