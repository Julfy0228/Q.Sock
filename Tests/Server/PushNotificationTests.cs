using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using NUnit.Framework;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class PushNotificationTests
{
    [Test]
    public void BrowserPushAcceptsValidP256Subscription()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(false).Q;
        var publicKey = WebEncoders.Base64UrlEncode([4, ..point.X!, ..point.Y!]);
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var request = new BrowserPushSettings(
            "https://fcm.googleapis.com/fcm/send/a",
            publicKey,
            secret,
            true,
            [],
            []
        );

        Assert.That(BrowserPushService.Validate(request), Is.True,
            "Подписка с настоящим ключом P-256 должна приниматься.");
    }

    [Test]
    public void BrowserPushRejectsInvalidCurvePoint()
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(false).Q;
        var publicKey = WebEncoders.Base64UrlEncode([4, ..point.X!, ..point.Y!]);
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var request = new BrowserPushSettings(
            "https://fcm.googleapis.com/fcm/send/a",
            new string('A', 87),
            secret,
            true,
            [],
            []
        );

        Assert.That(BrowserPushService.Validate(request), Is.False, "Некорректная точка кривой отклоняется.");
    }

    [TestCase("http://fcm.googleapis.com/fcm/send/a")]
    [TestCase("https://127.0.0.1/push")]
    [TestCase("https://fcm.googleapis.com.example.test/push")]
    [TestCase("https://fcm.googleapis.com:444/push")]
    [TestCase("https://127.0.0.1@fcm.googleapis.com/push")]
    [TestCase("https://fcm.googleapis.com/push#fragment")]
    public void BrowserPushRejectsArbitraryDeliveryEndpoint(string endpoint)
    {
        using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = key.ExportParameters(false).Q;
        var publicKey = WebEncoders.Base64UrlEncode([4, ..point.X!, ..point.Y!]);
        var secret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16));
        var request = new BrowserPushSettings(endpoint, publicKey, secret, true, [], []);

        Assert.That(BrowserPushService.Validate(request), Is.False,
            "Произвольный адрес доставки отклоняется.");
    }

    [Test]
    public void AndroidPushAcceptsValidSubscription()
    {
        var settings = new AndroidPushSettings(
            new string('x', 64) + ":device_token-1",
            Guid.NewGuid(),
            true,
            false,
            [],
            []
        );

        Assert.That(AndroidPushService.Validate(settings), Is.True, "Подписка Android должна приниматься.");
    }

    [Test]
    public void AndroidPushRejectsUrlInsteadOfToken()
    {
        var settings = new AndroidPushSettings(
            new string('x', 64) + ":device_token-1",
            Guid.NewGuid(),
            true,
            false,
            [],
            []
        );

        Assert.That(AndroidPushService.Validate(settings with { Token = "https://example.org/push" }), Is.False,
            "URL не является токеном FCM.");
    }

    [Test]
    public void AndroidPushRejectsEmptyInstallationKey()
    {
        var settings = new AndroidPushSettings(
            new string('x', 64) + ":device_token-1",
            Guid.NewGuid(),
            true,
            false,
            [],
            []
        );

        Assert.That(AndroidPushService.Validate(settings with { Key = Guid.Empty }), Is.False,
            "Нужен ключ установки.");
    }

    [Test]
    public void AndroidPushRejectsTooManyMutedChats()
    {
        var settings = new AndroidPushSettings(
            new string('x', 64) + ":device_token-1",
            Guid.NewGuid(),
            true,
            false,
            [],
            []
        );

        Assert.That(AndroidPushService.Validate(settings with { MutedChats = new Guid[501] }), Is.False,
            "Список приглушённых чатов ограничен.");
    }
}
