using System.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Plugins.Moodle;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class MoodleSignatureTests
{
    [Test]
    public async Task SignedRequestsVerifyAndRejectReplayAndTampering()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var connector = fixture.Get<MoodleService>();
        const string body = "{\"courseId\":42,\"subject\":\"student\"}";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var request = SignedRequest(now, body);

        await ApiAssert.Status(401, () => connector.Verify(request, body + " "));
        await ApiAssert.Status(401, () => connector.Verify(SignedRequest(now - 180, body), body));

        Assert.That((await connector.Verify(request, body)).Id, Is.EqualTo("fixture"),
            "Запрос с верной подписью должен пройти.");

        fixture.Get<ChatDbContext>().ChangeTracker.Clear();
        await ApiAssert.Status(409, () => connector.Verify(request, body));
    }

    private static HttpRequest SignedRequest(long time, string body)
    {
        var request = new DefaultHttpContext().Request;
        request.Headers["X-QSock-Connection"] = "fixture";
        request.Headers["X-QSock-Time"] = time.ToString(System.Globalization.CultureInfo.InvariantCulture);
        request.Headers["X-QSock-Signature"] = Convert.ToHexStringLower(
            HMACSHA256.HashData(
                Encoding.UTF8.GetBytes(ServerFixture.MoodleSecret),
                Encoding.UTF8.GetBytes($"{time}\n{body}")
            )
        );
        return request;
    }
}
