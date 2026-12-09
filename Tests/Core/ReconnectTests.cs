using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class ReconnectTests
{
    [Test]
    public async Task RequestIsRetriedWithRefreshedTokenAndStopsAfterRepeated401()
    {
        var previous = TestHttp.Session("old");
        var updated = TestHttp.Session("new");
        var apiTokens = new List<string?>();
        var refreshes = 0;
        using var handler = new TestHttp.Handler(async (request, token) =>
        {
            if (request.RequestUri!.AbsolutePath == "/api/auth/refresh")
            {
                refreshes++;
                var payload = await request.Content!.ReadFromJsonAsync<RefreshRequest>(cancellationToken: token);
                Assert.That(payload?.SessionId, Is.EqualTo(previous.SessionId),
                    "Обновление должно отправить данные текущей сессии.");
                Assert.That(payload?.RefreshToken, Is.EqualTo(previous.RefreshToken),
                    "Обновление должно отправить данные текущей сессии.");
                return TestHttp.Reply(updated);
            }
            apiTokens.Add(request.Headers.Authorization?.Parameter);
            return apiTokens.Count == 2
                ? TestHttp.Reply(new { value = 42 })
                : TestHttp.Reply(new { error = "fixture unauthorized" }, HttpStatusCode.Unauthorized);
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(previous);

        var result = await client.Get<JsonElement>("api/me");

        Assert.That(result.GetProperty("value").GetInt32(), Is.EqualTo(42),
            "После 401 запрос должен повториться с обновлённым токеном.");
        Assert.That(refreshes, Is.EqualTo(1), "После 401 запрос должен повториться с обновлённым токеном.");
        Assert.That(apiTokens, Is.EqualTo(new string?[] { "old", "new" }),
            "После 401 запрос должен повториться с обновлённым токеном.");

        client.Restore(previous);
        var error = await ExpectAsync<HttpRequestException>(() => client.Get<JsonElement>("api/me"));

        Assert.That(error.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized),
            "После повторного 401 клиент должен вернуть ошибку сервера.");
        Assert.That(error.Message, Is.EqualTo("fixture unauthorized"),
            "После повторного 401 клиент должен вернуть ошибку сервера.");
        Assert.That(refreshes, Is.EqualTo(2), "Повторные ответы 401 не должны зациклить обновление.");
        Assert.That(apiTokens.Count, Is.EqualTo(4), "Повторные ответы 401 не должны зациклить обновление.");
    }

    private static async Task<T> ExpectAsync<T>(Func<Task> action) where T : Exception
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

    [Test]
    public void LongNetworkOutageDoesNotStopReconnection()
    {
        Assert.That(
            MessengerClient.ReconnectDelay(7, new HttpRequestException(), true),
            Is.EqualTo(TimeSpan.FromSeconds(30)),
            "Длительный сетевой обрыв не должен останавливать переподключение.");
    }

    [Test]
    public void UnauthorizedRejectionStopsReconnection()
    {
        Assert.That(
            MessengerClient.ReconnectDelay(
                2,
                new InvalidOperationException(
                    "Ошибка подключения",
                    new HttpRequestException("Сеанс завершён", null, HttpStatusCode.Unauthorized)
                ),
                true
            ),
            Is.Null,
            "При отклонённой авторизации переподключение должно остановиться."
        );
    }

    [Test]
    public void LogoutStopsReconnection()
    {
        Assert.That(
            MessengerClient.ReconnectDelay(0, null, false),
            Is.Null,
            "После выхода переподключение должно остановиться."
        );
    }
}
