using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Shared.Plugins;
using ServerModule = Q.Sock.Shared.Plugins.ServerModule<
    Microsoft.Extensions.DependencyInjection.IServiceCollection,
    Microsoft.Extensions.Configuration.IConfiguration,
    Microsoft.AspNetCore.Routing.RouteGroupBuilder>;

namespace Q.Sock.BrowserFixture;

// This assembly is a test-only external plugin, built without a reference to the host.
public sealed class BrowserFixture : ServerModule
{
    private int startupLimit;

    public override ModuleManifest Manifest { get; } = new("browserfixture", "Browser fixture", 1,
        [new ModuleScreen("overview", "Fixture overview", "list",
            "/api/modules/browserfixture/overview", [], Location: "admin")]);

    public override PluginMetadata Metadata => new("1.0.0", "CI fixture", "External browser test plugin");
    public override bool AdminOnly => true;
    public override PluginSetting[] Settings =>
    [
        new("Token", "Fixture token", "secret", Required: true),
        new("Limit", "Fixture limit", "integer", Minimum: 1, Maximum: 10),
        new("Mode", "Fixture mode", "select", Options: [new("basic", "Basic"), new("advanced", "Advanced")]),
        new("Flag", "Fixture flag", "boolean")
    ];

    public override void ConfigureServices(IServiceCollection services, IConfiguration configuration)
        => startupLimit = configuration.GetValue<int>("Limit");

    public override void MapEndpoints(RouteGroupBuilder routes)
        => routes.MapGet("/overview", () => new ModuleListItem[]
        {
            new("Fixture runtime", $"Startup limit: {startupLimit}")
        });
}
