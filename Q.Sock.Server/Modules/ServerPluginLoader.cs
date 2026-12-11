using System.Reflection;
using System.Runtime.Loader;

namespace Q.Sock.Server.Modules;

public static partial class ServerModules
{
    public static void LoadServerModules(this WebApplicationBuilder builder)
    {
        var contentRoot = builder.Environment.ContentRootPath;
        var instanceDirectory = builder.Configuration["InstanceConfiguration"] is { Length: > 0 } instance
            ? Path.GetDirectoryName(Path.GetFullPath(instance))! : contentRoot;
        var path = Path.GetFullPath(builder.Configuration["Plugins:Directory"] ?? "Plugins", instanceDirectory);
        if (!Directory.Exists(path))
            return;

        var discoveryOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = 1,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        foreach (var assemblyPath in Directory.EnumerateFiles(path, "*.dll", discoveryOptions).Order(StringComparer.Ordinal))
        {
            if (builder.Services.Any(service => service.ImplementationInstance is ServerModule module &&
                string.Equals(module.GetType().Assembly.Location, assemblyPath, StringComparison.Ordinal)))
                continue;

            try
            {
                var module = ReadPlugin(assemblyPath);
                if (module is not null)
                    AddServerModule(builder, module, enabledByDefault: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                ReflectionTypeLoadException or TypeLoadException or InvalidOperationException or TargetInvocationException)
            {
                throw new InvalidOperationException($"Не удалось подключить серверный плагин из {assemblyPath}.", exception);
            }
        }
    }

    private static ServerModule? ReadPlugin(string assemblyPath)
    {
        Assembly assembly;
        try
        {
            assembly = new ServerPluginLoadContext(assemblyPath).LoadFromAssemblyPath(assemblyPath);
        }
        catch (BadImageFormatException)
        {
            // Plugin directories can also contain native dependencies.
            return null;
        }
        var modules = assembly.GetExportedTypes().Where(type => !type.IsAbstract &&
            typeof(ServerModule).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) is not null).ToArray();
        if (modules.Length > 1)
            throw new InvalidOperationException("DLL плагина должна содержать один открытый класс ServerModule.");
        return modules.Length == 1 ? (ServerModule)Activator.CreateInstance(modules[0])! : null;
    }

    private sealed class ServerPluginLoadContext(string assemblyPath) : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver = new(assemblyPath);

        protected override Assembly? Load(AssemblyName name)
        {
            // These assemblies supply the types exchanged by the host and the plugins.
            if (name.Name is "Q.Sock.Server" or "Q.Sock.Shared" or "Microsoft.Data.Sqlite" ||
                name.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true)
                return Default.LoadFromAssemblyName(name);
            return resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name) =>
            resolver.ResolveUnmanagedDllToPath(name) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}
