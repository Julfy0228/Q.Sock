using System.Reflection;
using System.Runtime.Loader;
using Q.Sock.Core.Plugins;

namespace Q.Sock.UI.Plugins;

public sealed class LoadedClientPlugin(
    PluginPackage package,
    ClientPlugin instance,
    AssemblyLoadContext context
) : IAsyncDisposable
{
    public PluginPackage Package { get; } = package;
    public ClientPlugin Instance { get; } = instance;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await TrustedPluginLoader.DisposePlugin(Instance);
        }
        finally
        {
            if (context.IsCollectible)
                context.Unload();
        }
    }
}

public sealed class TrustedPluginLoader(
    PublisherTrustStore trust,
    IPluginSignatureVerifier? signatures = null
)
{
    public async Task<LoadedClientPlugin> Load(Uri server, PluginPackage package, byte[] bytes)
    {
        await (signatures ?? new ManagedPluginSignatureVerifier()).Verify(package, bytes);
        if (!await trust.IsTrusted(server, package))
            throw new UnauthorizedAccessException(
                "Издатель модуля ещё не одобрен для этого сервера."
            );
        if (package.ApiVersion != PluginPackage.CurrentApiVersion)
            throw new InvalidDataException("Пересоберите модуль под текущую версию API клиента.");

        var context = new ClientPluginLoadContext(
            $"{package.Id}:{package.Version}:{package.Sha256}"
        );
        ClientPlugin? instance = null;
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            var assembly = context.LoadFromStream(stream);
            foreach (var type in PluginDiscovery.Find<ClientPlugin>(assembly))
            {
                var candidate = (ClientPlugin)Activator.CreateInstance(type)!;
                try
                {
                    if (candidate.Id != package.Id)
                        continue;
                    if (instance is not null)
                        throw new InvalidDataException($"В сборке повторяется модуль «{package.Id}».");
                    if (candidate.Version != package.Version)
                        throw new InvalidDataException("Версия модуля не совпадает с подписанным пакетом.");
                    instance = candidate;
                }
                finally
                {
                    if (!ReferenceEquals(candidate, instance))
                        await DisposePlugin(candidate);
                }
            }
            if (instance is null)
                throw new InvalidDataException($"В сборке нет модуля «{package.Id}».");
            return new LoadedClientPlugin(package, instance, context);
        }
        catch
        {
            try
            {
                if (instance is not null)
                    await DisposePlugin(instance);
            }
            finally
            {
                if (context.IsCollectible)
                    context.Unload();
            }
            throw;
        }
    }

    internal static async ValueTask DisposePlugin(ClientPlugin plugin)
    {
        if (plugin is IAsyncDisposable asynchronous)
            await asynchronous.DisposeAsync();
        else if (plugin is IDisposable disposable)
            disposable.Dispose();
    }

    private sealed class ClientPluginLoadContext(string name)
        : AssemblyLoadContext(
            name,
            isCollectible: !OperatingSystem.IsBrowser() && !OperatingSystem.IsAndroid()
        )
    {
        protected override Assembly? Load(AssemblyName requested) =>
            Default.Assemblies.FirstOrDefault(assembly =>
                assembly.GetName().Name == requested.Name
            );
    }
}
