using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.UI.Plugins;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Plugins;

[TestFixture]
[Category("Unit")]
internal sealed class PluginCacheTests : PluginTestBase
{
    [Test]
    public async Task CorruptedCacheIsRepairedFromServer()
    {
        await Trust.Trust(Server, Package);
        using var temp = PluginTestEnvironment.CreateTempDirectory("cache");
        var cache = new FilePluginCache(temp.Path);
        var handler = new ModuleHandler(Bytes);
        await using var client = new MessengerClient(Server.AbsoluteUri, handler);
        client.Restore(PluginInstallerTests.SyntheticSession());
        var installer = new ClientPluginInstaller(cache, Trust);

        await using var installed = await installer.Install(client, Package, _ => Task.FromResult(false));
        var downloadsBeforeCorruption = handler.Downloads;

        await cache.Write(
            PluginCacheKeys.Server(Server),
            PluginCacheKeys.Package(Package),
            "corrupted cache"u8.ToArray()
        );

        await using var repaired = await installer.Install(client, Package, _ => Task.FromResult(false));

        Assert.That(repaired, Is.Not.Null, "Испорченный кэш должен загружаться заново.");
        Assert.That(handler.Downloads, Is.EqualTo(downloadsBeforeCorruption + 1),
            "Испорченный кэш должен загружаться заново.");
    }

    [Test]
    public async Task PruneRemovesOnlyObsoletePackagesOfCurrentServer()
    {
        using var temp = PluginTestEnvironment.CreateTempDirectory("cache");
        var directory = temp.Path;
        var cache = new FilePluginCache(directory);
        var serverKey = PluginCacheKeys.Server(Server);
        var key = PluginCacheKeys.Package(Package);
        var anotherServer = new Uri("https://another-server.example/");
        var anotherKey = PluginCacheKeys.Server(anotherServer);

        await cache.Write(serverKey, key, Bytes);
        await cache.Write(serverKey, "obsolete", Bytes);
        await cache.Write(anotherKey, "another", Bytes);

        await cache.Prune(serverKey, [key]);

        Assert.That(await cache.Read(serverKey, "obsolete"), Is.Null,
            "Очистка должна удалять устаревшие пакеты текущего сервера.");
        Assert.That(await cache.Read(anotherKey, "another"), Is.Not.Null,
            "Очистка должна удалять только устаревшие пакеты текущего сервера.");
    }
}
