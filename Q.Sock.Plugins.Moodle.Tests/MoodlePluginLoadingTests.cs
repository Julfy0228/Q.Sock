using System.Runtime.Loader;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Server.Modules;
using Q.Sock.Server.Modules.Moodle;

namespace Q.Sock.Plugins.Moodle.Tests;

public sealed class MoodlePluginLoadingTests
{
    [TestCase(false, null, true, true)]
    [TestCase(true, null, true, true)]
    [TestCase(false, "false", true, false)]
    [TestCase(false, null, false, false)]
    public async Task LoadsInstalledPluginUsingTheInstanceDirectory(bool subdirectory, string? enabled, bool configured, bool registered)
    {
        var fixture = Directory.CreateTempSubdirectory("qsock-plugin-test-").FullName;
        try
        {
            var plugins = Path.Combine(fixture, "Plugins");
            var pluginDirectory = Directory.CreateDirectory(subdirectory ? Path.Combine(plugins, "integration") : plugins).FullName;
            File.Copy(Environment.GetEnvironmentVariable("QSOCK_EXTERNAL_PLUGIN") ?? typeof(MoodleModule).Assembly.Location,
                Path.Combine(pluginDirectory, "Q.Sock.Moodle.dll"));

            var builder = WebApplication.CreateBuilder();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InstanceConfiguration"] = Path.Combine(fixture, "instance.json"),
                ["Modules:moodle:Enabled"] = enabled,
                ["Modules:moodle:SiteId"] = configured ? "test" : null,
                ["Modules:moodle:SharedSecret"] = configured ? "only-a-test-shared-key-that-is-at-least-32-bytes" : null,
            });
            builder.LoadServerModules();
            builder.LoadServerModules();
            var loaded = builder.Services
                .Where(service => service.ServiceType == typeof(ServerModule))
                .Select(service => (ServerModule)service.ImplementationInstance!)
                .SingleOrDefault();
            if (!registered)
            {
                Assert.That(loaded, Is.Null);
                await using var app = builder.Build();
                app.MapServerModules();
                await app.InitializeServerModulesAsync();
                return;
            }

            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.Manifest.Id, Is.EqualTo("moodle"));
            Assert.That(loaded.GetType().Assembly.GetReferencedAssemblies().Select(name => name.Name),
                Does.Not.Contain("Q.Sock.Server"));
            Assert.That(AssemblyLoadContext.GetLoadContext(loaded.GetType().Assembly),
                Is.Not.EqualTo(AssemblyLoadContext.Default));
        }
        finally
        {
            // The test runner holds the loaded assembly on Windows until it exits.
            if (!OperatingSystem.IsWindows())
                Directory.Delete(fixture, recursive: true);
        }
    }

    [Test]
    public void IgnoresAssemblyWithoutAServerModule()
    {
        var fixture = Directory.CreateTempSubdirectory("qsock-plugin-test-").FullName;
        try
        {
            var pluginDirectory = Directory.CreateDirectory(Path.Combine(fixture, "Plugins")).FullName;
            var library = typeof(Q.Sock.Shared.Plugins.ModuleManifest).Assembly.Location;
            File.Copy(library, Path.Combine(pluginDirectory, Path.GetFileName(library)));
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["Plugins:Directory"] = pluginDirectory;
            builder.LoadServerModules();
            Assert.That(builder.Services.Any(service => service.ServiceType == typeof(ServerModule)), Is.False);
        }
        finally
        {
            if (!OperatingSystem.IsWindows())
                Directory.Delete(fixture, recursive: true);
        }
    }
}
