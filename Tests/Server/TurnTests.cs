using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class TurnTests
{
    [Test]
    public void TurnUsernameContainsExpiryAndUser()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var user = Guid.Parse("813a2a12-1847-4419-a49c-fe170f059026");
        var config = TurnConfiguration();

        var entry = TurnCredentials.Create(config, user, now)!;

        Assert.That(entry.Username, Is.EqualTo("1800043200:813a2a1218474419a49cfe170f059026"),
            "TURN username содержит срок и ID пользователя.");
    }

    [Test]
    public void TurnCredentialUsesCoturnRestAuthentication()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var user = Guid.Parse("813a2a12-1847-4419-a49c-fe170f059026");
        const string secret = "local-testing-only";
        var config = TurnConfiguration();

        var entry = TurnCredentials.Create(config, user, now)!;
        var signature = HMACSHA1.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(entry.Username!));

        Assert.That(entry.Credential, Is.EqualTo(Convert.ToBase64String(signature)),
            "TURN password использует coturn REST-аутентификацию.");
    }

    [Test]
    public void TurnIsOptionalWhenNotConfigured()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var user = Guid.Parse("813a2a12-1847-4419-a49c-fe170f059026");
        var config = new ConfigurationBuilder().Build();

        Assert.That(TurnCredentials.Create(config, user, now), Is.Null, "TURN должен быть необязательным.");
    }

    private static IConfiguration TurnConfiguration()
    {
        const string secret = "local-testing-only";
        return new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["WebRtc:Turn:Urls:0"] = "turn:localhost:3478?transport=tcp",
            ["WebRtc:Turn:Secret"] = secret,
        }).Build();
    }
}
