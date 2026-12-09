using System.Net;
using System.Net.Http.Json;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Core;

/// <summary>Общие заглушки HTTP для клиентских тестов без сети.</summary>
internal static class TestHttp
{
    public static AuthResponse Session(string token) => new()
    {
        AccessToken = token,
        RefreshToken = token + "-refresh",
        ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
        SessionId = Guid.NewGuid(),
    };

    public static HttpResponseMessage Reply(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    public sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        ) => send(request, cancellationToken);
    }

    public sealed class NonSeekableStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
