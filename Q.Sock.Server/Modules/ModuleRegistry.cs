using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Q.Sock.Core.Plugins;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Modules;

public sealed class ModuleRegistry
{
    public List<ServerModule> Modules { get; } = [];

    public static ModuleRegistry Load(IConfiguration configuration)
    {
        var registry = new ModuleRegistry();
        var directory = Path.GetFullPath(
            configuration["ServerPlugins:Directory"]
                ?? Path.Combine(AppContext.BaseDirectory, "server-plugins")
        );
        if (!Directory.Exists(directory))
            return registry;

        var registered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories).Order())
        {
            Assembly assembly;
            try
            {
                assembly = new ServerModuleLoadContext(path).LoadFromAssemblyPath(path);
            }
            catch (BadImageFormatException)
            {
                continue;
            }

            foreach (var type in PluginDiscovery.Find<ServerModule>(assembly))
            {
                var module = (ServerModule)Activator.CreateInstance(type)!;
                if (!Regex.IsMatch(module.Id, "^[a-z][a-z0-9.-]{0,63}$") ||
                    !PluginDiscovery.IsVersion(module.Version))
                    throw new InvalidDataException($"Некорректный модуль: {type.FullName} ({path}).");
                if (!registered.Add(module.Id))
                    throw new InvalidDataException($"Повторный модуль «{module.Id}»: {path}.");
                if (module.IsEnabled(configuration))
                    registry.Modules.Add(module);
            }
        }
        return registry;
    }

    private sealed class ServerModuleLoadContext(string path)
        : AssemblyLoadContext(isCollectible: false)
    {
        private readonly AssemblyDependencyResolver resolver = new(path);

        protected override Assembly? Load(AssemblyName name)
        {
            var shared = Default.Assemblies.FirstOrDefault(assembly =>
                AssemblyName.ReferenceMatchesDefinition(assembly.GetName(), name)
            );
            if (shared is not null)
                return shared;
            var resolved = resolver.ResolveAssemblyToPath(name)
                ?? Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
            return File.Exists(resolved) ? LoadFromAssemblyPath(resolved) : null;
        }
    }
}

public static class ModuleExtensions
{
    public static void AddMessengerModules(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var registry = ModuleRegistry.Load(configuration);
        foreach (var module in registry.Modules)
            module.ConfigureServices(services, configuration);
        services.AddSingleton(registry);
        services.AddHostedService<LaunchNonceCleanupService>();
    }

    public static void MapMessengerModules(this WebApplication app)
    {
        foreach (var module in app.Services.GetRequiredService<ModuleRegistry>().Modules)
            module.MapEndpoints(app);
        app.MapGet(
            "/api/server",
            async (
                IConfiguration configuration,
                AccessService access,
                ExternalAuthentication authentication
            ) =>
            {
                var policy = await access.Policy();
                policy.AllowRegistration &= authentication.AllowsLocalRegistration;
                return new ServerInfo
                {
                    Name = configuration["Server:Name"] ?? "Q.Sock",
                    Policy = policy,
                };
            }
        );
        app.MapGet(
            "/api/ui/manifest",
            (ModuleRegistry registry, IWebHostEnvironment environment) =>
            {
                var modules = registry
                    .Modules.Select(module =>
                    {
                        var description = module.Describe(environment);
                        if (description is not null)
                        {
                            description.Id = module.Id;
                            description.Version = module.Version;
                        }
                        return description;
                    })
                    .OfType<UiModule>()
                    .ToList();
                var version = Convert
                    .ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(modules)))
                    .ToLowerInvariant();
                return new UiManifest { Version = version, Modules = modules };
            }
        );
    }
}
