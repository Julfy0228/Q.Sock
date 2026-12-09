using System.Net;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tests.Plugins;

[TestFixture]
[Category("Unit")]
internal sealed class PluginInstallerTests : PluginTestBase
{
    [Test]
    public async Task DeclinedTrustLeavesModuleUninstalled()
    {
        using var temp = PluginTestEnvironment.CreateTempDirectory("installer");
        var cache = new FilePluginCache(temp.Path);
        var pendingTrust = new PublisherTrustStore(new MemoryPreferences());
        var handler = new ModuleHandler(Bytes);
        await using var client = new MessengerClient(Server.AbsoluteUri, handler);
        client.Restore(SyntheticSession());

        var declined = await new ClientPluginInstaller(cache, pendingTrust)
            .Install(client, Package, candidate =>
            {
                Assert.That(candidate.Id, Is.EqualTo(Package.Id),
                    "Запрос доверия должен показать устанавливаемый модуль.");
                return Task.FromResult(false);
            });

        Assert.That(declined, Is.Null, "Отказ должен оставить модуль неустановленным.");
        Assert.That(await pendingTrust.IsTrusted(Server, Package), Is.False,
            "Отказ не должен сохранять доверие.");
        Assert.That(
            await cache.Read(PluginCacheKeys.Server(Server), PluginCacheKeys.Package(Package)),
            Is.Null,
            "Отказ не должен записывать пакет в кэш."
        );
    }

    [Test]
    public async Task FirstInstallDownloadsPackageFromServer()
    {
        await Trust.Trust(Server, Package);
        using var temp = PluginTestEnvironment.CreateTempDirectory("installer");
        var cache = new FilePluginCache(temp.Path);
        var handler = new ModuleHandler(Bytes);
        await using var client = new MessengerClient(Server.AbsoluteUri, handler);
        client.Restore(SyntheticSession());
        var installer = new ClientPluginInstaller(cache, Trust);
        var downloadsBeforeInstall = handler.Downloads;

        await using var installed = await installer.Install(
            client,
            Package,
            _ => throw new InvalidOperationException("Повторное доверие не должно запрашиваться.")
        );

        Assert.That(installed, Is.Not.Null, "Пакет должен быть установлен.");
        Assert.That(handler.Downloads, Is.EqualTo(downloadsBeforeInstall + 1),
            "Первый пакет должен скачиваться с сервера.");
    }

    [Test]
    public async Task RepeatedInstallUsesVerifiedCacheWithoutNewDownloads()
    {
        await Trust.Trust(Server, Package);
        using var temp = PluginTestEnvironment.CreateTempDirectory("installer");
        var cache = new FilePluginCache(temp.Path);
        var handler = new ModuleHandler(Bytes);
        await using var client = new MessengerClient(Server.AbsoluteUri, handler);
        client.Restore(SyntheticSession());
        var installer = new ClientPluginInstaller(cache, Trust);

        await using var installed = await installer.Install(client, Package, _ => Task.FromResult(false));
        var downloadsAfterFirstInstall = handler.Downloads;

        await using var cached = await installer.Install(client, Package, _ => Task.FromResult(false));

        Assert.That(cached, Is.Not.Null, "Повторный запуск должен использовать проверенный кэш.");
        Assert.That(handler.Downloads, Is.EqualTo(downloadsAfterFirstInstall),
            "Повторный запуск должен использовать проверенный кэш.");
    }

    internal static AuthResponse SyntheticSession() => new()
    {
        AccessToken = "synthetic-test-token",
        RefreshToken = "synthetic-refresh",
        ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
    };
}
