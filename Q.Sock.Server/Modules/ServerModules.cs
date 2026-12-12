using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Q.Sock.Shared.Plugins;

namespace Q.Sock.Server.Modules;

public static partial class ServerModules
{
    public static void AddServerModule<TModule>(this WebApplicationBuilder builder) where TModule : ServerModule, new()
        => AddServerModule(builder, new TModule());

    private static void AddServerModule(WebApplicationBuilder builder, ServerModule module, bool enabledByDefault = false)
    {
        var id = module.Manifest.Id;
        if (!ModuleIdPattern().IsMatch(id))
            throw new InvalidOperationException($"Некорректный идентификатор модуля: {id}.");

        var registry = Registry(builder);
        var metadata = module.Metadata;
        var assembly = module.GetType().Assembly;
        var shared = typeof(ModuleManifest).Assembly.GetName().Version;
        var requested = assembly.GetReferencedAssemblies().FirstOrDefault(a => a.Name == "Q.Sock.Shared")?.Version;
        var fields = module.Settings;
        PluginRegistry.ValidateSchema(fields);
        var registration = new PluginRegistration(id, module.Manifest.Title,
            metadata with { Version = metadata.Version ?? assembly.GetName().Version?.ToString() },
            requested?.ToString() ?? "unknown", fields, enabledByDefault, "disabled", null);
        registry.Add(registration);
        var configuration = builder.Configuration.GetSection($"Modules:{id}");
        if (!PluginRegistry.Compatible(requested, shared))
        {
            registry.Update(registration with { Status = "incompatible", Diagnostic = "Несовместимая версия Shared." });
            return;
        }
        if (!(configuration.GetValue<bool?>("Enabled") ?? enabledByDefault)) return;
        if (!module.IsConfigured(configuration) || fields.Any(f => f.Required && string.IsNullOrWhiteSpace(configuration[f.Key])
            || configuration[f.Key] is string value && !PluginRegistry.ValidValue(f,value)))
        {
            registry.Update(registration with { Status = "unconfigured", Diagnostic = "Проверьте обязательные настройки." });
            return;
        }
        module.ConfigureServices(builder.Services, configuration);
        builder.Services.AddSingleton<ServerModule>(module);
        registry.Update(registration with { Status = "loaded" });
    }

    public static async Task InitializeServerModulesAsync(this WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        foreach (var module in scope.ServiceProvider.GetServices<ServerModule>())
            await module.InitializeAsync(scope.ServiceProvider, app.Lifetime.ApplicationStopping);
    }

    public static void MapServerModules(this WebApplication app)
    {
        var modules = app.Services.GetServices<ServerModule>().OrderBy(module => module.Manifest.Id, StringComparer.Ordinal).ToArray();
        var catalog = app.MapGroup("/api/modules").RequireAuthorization();
        catalog.MapGet("", async (ClaimsPrincipal user, HttpContext http, IAuthorizationService authorization) =>
        {
            var visible = new List<ModuleManifest>();
            foreach (var module in modules)
                if ((!module.AdminOnly || (await authorization.AuthorizeAsync(user, http, "qsock-plugin-admin")).Succeeded)
                    && (module.AuthorizationPolicy is not { } policy || (await authorization.AuthorizeAsync(user, http, policy)).Succeeded))
                    visible.Add(module.AdminOnly ? module.Manifest : module.Manifest with
                    {
                        Screens = module.Manifest.Screens.Where(s => s.Location != "admin").ToArray(),
                        Patches = module.Manifest.Patches?.Where(p => p.Target != "admin.sections").ToArray()
                    });
            return visible;
        });

        foreach (var module in modules)
        {
            var routes = catalog.MapGroup("/" + module.Manifest.Id);
            if (module.AdminOnly) routes.RequireAuthorization("qsock-plugin-admin");
            if (module.AuthorizationPolicy is { } policy)
                routes.RequireAuthorization(policy);
            module.MapEndpoints(routes);
        }
    }

    private static PluginRegistry Registry(WebApplicationBuilder builder)
    {
        if (builder.Services.SingleOrDefault(s => s.ServiceType == typeof(PluginRegistry))?.ImplementationInstance is PluginRegistry existing)
            return existing;
        var registry = new PluginRegistry();
        builder.Services.AddSingleton(registry);
        return registry;
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,62}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleIdPattern();
}
