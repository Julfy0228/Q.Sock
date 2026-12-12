using Microsoft.Extensions.Configuration;
using Q.Sock.Server.Modules;

namespace Q.Sock.Server.Tests;

public sealed class PluginSettingsTests
{
    [Test]
    public void OverridesAreProtectedPersistentAndRestartOnly()
    {
        var directory = Directory.CreateTempSubdirectory("qsock-plugin-test-").FullName;
        try
        {
            var config = new ConfigurationManager();
            config["Modules:demo:Token"]="manual-secret";
            var store = new PluginSettingsStore(directory,config);
            store.Save("demo",new Dictionary<string,string?> { ["Token"]="new-private-token", ["Enabled"]="false" });
            Assert.That(store.Desired("Modules:demo:Token"),Is.EqualTo("new-private-token"));
            Assert.That(store.StartupOverrides(),Is.Empty);
            Assert.That(store.Pending("demo"),Is.True);
            Assert.That(File.ReadAllText(Path.Combine(directory,"plugin-settings.protected")),Does.Not.Contain("new-private-token"));
            var restarted = new PluginSettingsStore(directory,config);
            Assert.That(restarted.StartupOverrides()["Modules:demo:Token"],Is.EqualTo("new-private-token"));
            Assert.That(restarted.Pending("demo"),Is.False);
            restarted.Save("demo",new Dictionary<string,string?> { ["Token"]=null });
            Assert.That(restarted.Desired("Modules:demo:Token"),Is.EqualTo("manual-secret"));
            Assert.That(restarted.Pending("demo"),Is.True);
        }
        finally { Directory.Delete(directory,true); }
    }

    [Test]
    public void ValidatesTypesAndCompatibility()
    {
        Assert.That(PluginRegistry.Compatible(new Version(0,2,0,0),new Version(0,2,1,0)),Is.True);
        Assert.That(PluginRegistry.Compatible(new Version(0,1,0,0),new Version(0,2,0,0)),Is.False);
        var field = new PluginSetting("Limit","Limit","integer",Minimum:1,Maximum:10);
        Assert.That(PluginRegistry.ValidValue(field,"5"),Is.True);
        Assert.That(PluginRegistry.ValidValue(field,"11"),Is.False);
        Assert.That(PluginRegistry.ValidValue(field,"abc"),Is.False);
    }
}
