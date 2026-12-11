using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Q.Sock.Shared.Models.Modules;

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

        var configuration = builder.Configuration.GetSection($"Modules:{id}");
        if (!(configuration.GetValue<bool?>("Enabled") ?? enabledByDefault) || !module.IsConfigured(configuration))
            return;

        if (builder.Services.Any(service =>
            service.ImplementationInstance is ServerModule existing && existing.Manifest.Id == id))
            throw new InvalidOperationException($"Модуль {id} уже зарегистрирован.");

        module.ConfigureServices(builder.Services, configuration);
        builder.Services.AddSingleton<ServerModule>(module);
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
        catalog.MapGet("", async (ClaimsPrincipal user, IAuthorizationService authorization) =>
        {
            var visible = new List<ModuleManifest>();
            foreach (var module in modules)
                if (module.AuthorizationPolicy is not { } policy
                    || (await authorization.AuthorizeAsync(user, policy)).Succeeded)
                    visible.Add(module.Manifest);
            return visible;
        });

        foreach (var module in modules)
        {
            var routes = catalog.MapGroup("/" + module.Manifest.Id);
            if (module.AuthorizationPolicy is { } policy)
                routes.RequireAuthorization(policy);
            module.MapEndpoints(routes);
        }
    }

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,62}\z", RegexOptions.CultureInvariant)]
    private static partial Regex ModuleIdPattern();
}
