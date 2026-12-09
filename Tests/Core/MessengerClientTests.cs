using NUnit.Framework;
using Q.Sock.Core;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class MessengerClientTests
{
    [Test]
    public void NormalizeServerPreservesExplicitHttpsOrigin()
    {
        Assert.That(
            MessengerClient.NormalizeServer("https://example.org").AbsoluteUri,
            Is.EqualTo("https://example.org/"),
            "Нормализация сервера нарушена.");
    }

    [Test]
    public void NormalizeServerKeepsExplicitHttpForIpv4Address()
    {
        Assert.That(
            MessengerClient.NormalizeServer(" http://192.0.2.10:5211/ ").AbsoluteUri,
            Is.EqualTo("http://192.0.2.10:5211/"),
            "Явный HTTP должен сохраняться для IPv4-адреса."
        );
    }

    [Test]
    public void NormalizeServerDefaultsToHttpsForAddressWithoutScheme()
    {
        Assert.That(
            MessengerClient.NormalizeServer("example.org:5443").AbsoluteUri,
            Is.EqualTo("https://example.org:5443/"),
            "Для адреса без схемы должен использоваться HTTPS."
        );
    }

    [Test]
    public void NormalizeServerRejectsNonHttpScheme()
    {
        Assert.That(
            () => MessengerClient.NormalizeServer("ftp://example.org"),
            Throws.TypeOf<ArgumentException>(),
            "Схема, отличная от HTTP(S), не должна приниматься."
        );
    }

    [Test]
    public void NormalizeServerRejectsUserInfoInAddress()
    {
        Assert.That(
            () => MessengerClient.NormalizeServer("https://user:secret@example.org"),
            Throws.TypeOf<ArgumentException>(),
            "Учётные данные в адресе сервера не должны приниматься."
        );
    }

    [Test]
    public async Task DownloadLimitedReadsAllowedStreamEntirely()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var handler = new TestHttp.Handler((request, _) =>
        {
            HttpContent content = request.RequestUri!.AbsolutePath == "/stream"
                ? new StreamContent(new TestHttp.NonSeekableStream(bytes))
                : new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(TestHttp.Session("download"));

        Assert.That(await client.DownloadLimited("stream", 4), Is.EqualTo(bytes),
            "Допустимый поток должен считываться целиком.");
    }

    [Test]
    public async Task DownloadLimitedRejectsOversizedStream()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var handler = new TestHttp.Handler((request, _) =>
        {
            HttpContent content = request.RequestUri!.AbsolutePath == "/stream"
                ? new StreamContent(new TestHttp.NonSeekableStream(bytes))
                : new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(TestHttp.Session("download"));

        Assert.That(
            async () => await client.DownloadLimited("stream", 3),
            Throws.TypeOf<System.IO.InvalidDataException>(),
            "Превышение лимита потока должно отклоняться."
        );
    }

    [Test]
    public async Task DownloadLimitedRejectsOversizedKnownSizeContent()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var handler = new TestHttp.Handler((request, _) =>
        {
            HttpContent content = request.RequestUri!.AbsolutePath == "/stream"
                ? new StreamContent(new TestHttp.NonSeekableStream(bytes))
                : new ByteArrayContent(bytes);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        });
        await using var client = new MessengerClient("https://unit.test", handler);
        client.Restore(TestHttp.Session("download"));

        Assert.That(
            async () => await client.DownloadLimited("known-size", 3),
            Throws.TypeOf<System.IO.InvalidDataException>(),
            "Превышение лимита вложения с известным размером должно отклоняться."
        );
    }
}
