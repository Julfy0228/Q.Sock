using System.Security.Cryptography;
using NUnit.Framework;
using Q.Sock.Core.Plugins;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tests.Plugins;

[TestFixture]
[Category("Unit")]
internal sealed class PluginLoadingTests : PluginTestBase
{
    [Test]
    public async Task TrustedPublisherAllowsRealSeparatelyBuiltModule()
    {
        await Trust.Trust(Server, Package);

        await using var loaded = await Loader.Load(Server, Package, Bytes);

        Assert.That(loaded.Instance.Id, Is.EqualTo("moodle"),
            "Не удалось создать реальный отдельно собранный модуль.");
        Assert.That(loaded.Instance.GetType().BaseType, Is.EqualTo(typeof(ClientPlugin)),
            "Контракт дублируется между контекстами загрузки.");
        Assert.That(loaded.Instance.Version, Is.EqualTo(Package.Version),
            "Версия плагина не совпала с манифестом.");
    }

    [Test]
    public async Task AnotherServerOriginIsRejected()
    {
        await Trust.Trust(Server, Package);

        await Denied(() => Loader.Load(new Uri("https://another-server.example/"), Package, Bytes));
    }

    [Test]
    public async Task VersionMismatchIsRejectedAndUpdateLoadsInSeparateContext()
    {
        await Trust.Trust(Server, Package);
        await using var loaded = await Loader.Load(Server, Package, Bytes);

        Package.Version = "99.0.0";
        Sign(Package, Publisher);
        await Invalid(() => Loader.Load(Server, Package, Bytes));

        Package.Version = loaded.Instance.Version;
        Sign(Package, Publisher);
        await using var update = await Loader.Load(Server, Package, Bytes);

        Assert.That(
            update.Instance.GetType().Assembly,
            Is.Not.SameAs(loaded.Instance.GetType().Assembly),
            "Обновление должно загружаться в отдельный контекст."
        );
    }

    [Test]
    public async Task MultipleClientPluginsAreDiscoveredInOneAssembly()
    {
        var fixtureBytes = await File.ReadAllBytesAsync(PluginTestEnvironment.PluginFixtureDll);
        Package.Sha256 = Convert.ToHexString(SHA256.HashData(fixtureBytes));
        foreach (var (id, version) in new[] { ("second-client", "2.3.0"), ("first-client", "1.2.0") })
        {
            Package.Id = id;
            Package.Version = version;
            Sign(Package, Publisher);
            await Trust.Trust(Server, Package);

            await using var multiple = await Loader.Load(Server, Package, fixtureBytes);

            Assert.That(multiple.Instance.Id, Is.EqualTo(id),
                "Загружен чужой клиентский модуль из общей DLL.");
            Assert.That(multiple.Instance.Version, Is.EqualTo(version),
                "Загружен чужой клиентский модуль из общей DLL.");
        }
    }

    [Test]
    public async Task UnknownModuleIdFromSharedAssemblyIsRejected()
    {
        var fixtureBytes = await File.ReadAllBytesAsync(PluginTestEnvironment.PluginFixtureDll);
        Package.Sha256 = Convert.ToHexString(SHA256.HashData(fixtureBytes));
        Package.Id = "unknown";
        Sign(Package, Publisher);
        await Trust.Trust(Server, Package);

        await Invalid(() => Loader.Load(Server, Package, fixtureBytes));
    }
}
