using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Q.Sock.Server.Modules;

namespace Q.Sock.Tests.Plugins;

[TestFixture]
[Category("Unit")]
internal sealed class ServerModuleTests
{
    [Test]
    public async Task BothServerModulesLoadFromSingleDll()
    {
        using var temp = PluginTestEnvironment.CreateTempDirectory("server-modules");
        var fixtureBytes = await File.ReadAllBytesAsync(PluginTestEnvironment.PluginFixtureDll);
        var fixtureFolder = Directory.CreateDirectory(Path.Combine(temp.Path, "server"));
        await File.WriteAllBytesAsync(Path.Combine(fixtureFolder.FullName, "fixture.dll"), fixtureBytes);

        var registry = ModuleRegistry.Load(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?> { ["ServerPlugins:Directory"] = fixtureFolder.FullName }
                )
                .Build()
        );

        Assert.That(
            registry.Modules.Select(module => (module.Id, module.Version)).OrderBy(module => module.Id),
            Is.EqualTo(new[] { ("first-server", "3.4.0"), ("second-server", "4.5.0") }),
            "Оба серверных модуля должны загрузиться из одной DLL."
        );
    }
}
