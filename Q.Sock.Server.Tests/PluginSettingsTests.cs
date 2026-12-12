using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Modules;

namespace Q.Sock.Server.Tests;

public sealed class PluginSettingsTests : ServerFixture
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
    public async Task AdminApiMasksSecretsAndRejectsUnknownFields()
    {
        var admin = await AddUser("admin",admin:true);
        var member = await AddUser("member");
        var builder = WebApplication.CreateBuilder();
        var registry = new PluginRegistry();
        builder.Services.AddSingleton(registry);
        builder.AddServerModule<DemoModule>();
        var directory = Directory.CreateTempSubdirectory("qsock-plugin-api-").FullName;
        try
        {
            var store = new PluginSettingsStore(directory,builder.Configuration);
            AdminPluginsController Controller(Guid actor) => As(new AdminPluginsController(registry,store,Db,Access),actor);
            Fails(403,()=>Controller(member.Id).List());
            Fails(403,()=>Controller(member.Id).Save("demo",new(true,null)));
            Fails(400,()=>Controller(admin.Id).Save("demo",new(null,new() { ["Other"]="x" })));
            Fails(400,()=>Controller(admin.Id).Save("demo",new(null,new() { ["Limit"]="999" })));
            var result = JsonSerializer.SerializeToElement(await Controller(admin.Id).Save("demo",
                new(true,new() { ["Token"]="private-token", ["Limit"]="5" })));
            Assert.That(result.ToString(),Does.Not.Contain("private-token"));
            Assert.That(result.GetProperty("RestartRequired").GetBoolean(),Is.True);
            var fields = result.GetProperty("Fields").EnumerateArray().ToArray();
            Assert.That(fields.Single(f=>f.GetProperty("Key").GetString()=="Token").GetProperty("HasValue").GetBoolean(),Is.True);
            Assert.That(JsonSerializer.Serialize(await Controller(admin.Id).List()),Does.Not.Contain("private-token"));
            Assert.That(store.Desired("Modules:demo:Token"),Is.EqualTo("private-token"));
        }
        finally { Directory.Delete(directory,true); }
    }

    public sealed class DemoModule : ServerModule
    {
        public override ModuleManifest Manifest => new("demo","Demo",1,[]);
        public override PluginSetting[] Settings => [new("Token","Token","secret"),new("Limit","Limit","integer",Minimum:1,Maximum:10)];
        public override void MapEndpoints(Microsoft.AspNetCore.Routing.RouteGroupBuilder routes) { }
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
