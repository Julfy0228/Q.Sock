using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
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

        var registry = builder.Services.Single(s => s.ServiceType == typeof(PluginRegistry)).ImplementationInstance as PluginRegistry
            ?? throw new InvalidOperationException("Plugin registry missing.");
        var shared = typeof(ModuleManifest).Assembly.GetName().Version;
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

            ServerModule? module;
            try
            {
                var requested = ReadSharedReference(assemblyPath);
                if (requested is null) continue;
                if (!PluginRegistry.Compatible(requested, shared))
                {
                    registry.Report(new(Path.GetFileName(assemblyPath), requested.ToString(), "incompatible",
                        "DLL собрана для несовместимой версии Shared."));
                    continue;
                }
                module = ReadPlugin(assemblyPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                ReflectionTypeLoadException or TypeLoadException or InvalidOperationException or TargetInvocationException
                or BadImageFormatException)
            {
                registry.Report(new(Path.GetFileName(assemblyPath), null, "failed",
                    "Не удалось прочитать или создать плагин. Проверьте DLL и зависимости."));
                continue;
            }

            // Do not swallow registration errors: the module may have partially modified the DI container.
            if (module is not null)
                AddServerModule(builder, module, enabledByDefault: true);
        }
    }

    internal static Version? ReadSharedReference(string assemblyPath)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata) return null;
        var metadata = pe.GetMetadataReader();
        foreach (var handle in metadata.AssemblyReferences)
        {
            var reference = metadata.GetAssemblyReference(handle);
            if (metadata.GetString(reference.Name) == "Q.Sock.Shared") return reference.Version;
        }
        return null;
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
            if (name.Name is "Q.Sock.Shared" or "Microsoft.Data.Sqlite" ||
                name.Name?.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) == true)
                return Default.LoadFromAssemblyName(name);
            return resolver.ResolveAssemblyToPath(name) is { } path ? LoadFromAssemblyPath(path) : null;
        }

        protected override IntPtr LoadUnmanagedDll(string name) =>
            resolver.ResolveUnmanagedDllToPath(name) is { } path ? LoadUnmanagedDllFromPath(path) : IntPtr.Zero;
    }
}
