using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class AuthenticationTests
{
    [Test]
    public async Task LoginAndRegisterUseDistinctRoutesAndReportSessionChanges()
    {
        var session = TestHttp.Session("login");
        var requests = new List<string>();
        using var handler = new TestHttp.Handler(async (request, token) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post),
                "Вход должен быть публичным POST без заголовка авторизации.");
            Assert.That(request.Headers.Authorization, Is.Null, "Вход должен быть публичным POST.");
            var payload = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken: token);
            Assert.That(payload.GetProperty("userName").GetString(), Is.EqualTo("tester"),
                "Логин потерян в запросе.");
            Assert.That(payload.GetProperty("deviceId").GetString(), Is.EqualTo("device-id"),
                "Идентификатор устройства потерян в запросе.");
            return TestHttp.Reply(session);
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        var changes = new List<AuthResponse>();
        client.SessionChanged += changes.Add;

        await client.Login("tester", "local-fixture", "device-id", "Device");
        await client.Login("tester", "local-fixture", "device-id", "Device", register: true);

        Assert.That(requests, Is.EqualTo(new[] { "/api/auth/login", "/api/auth/register" }),
            "Вход и регистрация используют разные маршруты.");
        Assert.That(changes, Has.Count.EqualTo(2), "Изменение сессии должно сообщаться подписчикам.");
        Assert.That(client.Session?.SessionId, Is.EqualTo(session.SessionId),
            "Изменение сессии должно сообщаться подписчикам.");
    }

    [Test]
    public async Task InvalidLocalPathsAreRejectedBeforeHttp()
    {
        var requests = new List<string>();
        using var handler = new TestHttp.Handler((request, _) =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(TestHttp.Reply(new { value = 1 }));
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(TestHttp.Session("local-paths"));

        foreach (var path in new[] { "//other.test/file", "/api/../file", "/\\other.test/file" })
            Assert.That(
                () => client.PublicGet<JsonElement>(path),
                Throws.TypeOf<ArgumentException>(),
                $"Локальный путь {path} не должен доходить до HTTP."
            );

        Assert.That(requests, Is.Empty, "Недопустимые локальные пути не должны доходить до HTTP.");
    }
}
