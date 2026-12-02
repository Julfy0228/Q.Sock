using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Q.Sock.Core.Plugins;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tools.ModulePack;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        if (args.Length != 3)
            throw new ArgumentException("Ожидаются: DLL, каталог пакетов и путь к ключу PEM.");

        var assemblyPath = Path.GetFullPath(args[0]);
        var directory = Path.GetFullPath(args[1]);
        var keyPath = Path.GetFullPath(args[2]);
        var bytes = await File.ReadAllBytesAsync(assemblyPath);
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        using var stream = new MemoryStream(bytes, writable: false);
        var assembly = new PackageLoadContext(assemblyPath).LoadFromStream(stream);
        var plugins = PluginDiscovery.Find<ClientPlugin>(assembly)
            .Select(type => (ClientPlugin)Activator.CreateInstance(type)!).ToArray();
        if (plugins.Length == 0)
            throw new InvalidDataException("В сборке нет классов ClientPlugin.");
        if (plugins.GroupBy(plugin => plugin.Id, StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new InvalidDataException("В сборке повторяются идентификаторы модулей.");

        var packages = (
            from plugin in plugins
            from target in new[] { "avalonia", "web", "android" }
            select new PluginPackage
            {
                Id = plugin.Id,
                Version = plugin.Version,
                Title = plugin.Title,
                Slot = plugin.Slot,
                Target = target,
                Sha256 = hash,
                AssetUrl = $"/api/ui/plugins/assets/{plugin.Id}/{target}/{hash}",
            }
        ).ToArray();
        foreach (var package in packages)
            package.ValidateMetadata();

        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(keyPath))
            publisher.ImportFromPem(await File.ReadAllTextAsync(keyPath));
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(keyPath)!);
            var options = new FileStreamOptions { Access = FileAccess.Write, Mode = FileMode.CreateNew };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            await using var key = new FileStream(keyPath, options);
            await using var writer = new StreamWriter(key);
            await writer.WriteAsync(publisher.ExportPkcs8PrivateKeyPem());
        }

        var publicKey = Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo());
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
        foreach (var package in packages)
        {
            package.PublisherKey = publicKey;
            package.Signature = Convert.ToBase64String(
                publisher.SignData(
                    package.SigningPayload(),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation
                )
            );
            package.Verify(bytes);
            var output = Path.Combine(directory, package.Id, package.Target);
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, "module.dll"), bytes);
            await File.WriteAllTextAsync(
                Path.Combine(output, "manifest.json"),
                JsonSerializer.Serialize(package, json)
            );
            Console.WriteLine($"{package.Id} {package.Version} {package.Target} · {package.PublisherFingerprint()}");
        }
    }

    private sealed class PackageLoadContext(string path) : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver dependencies = new(path);

        protected override Assembly? Load(AssemblyName name)
        {
            var shared = Default.Assemblies.FirstOrDefault(assembly =>
                AssemblyName.ReferenceMatchesDefinition(assembly.GetName(), name));
            if (shared is not null)
                return shared;
            var dependency = dependencies.ResolveAssemblyToPath(name)
                ?? Path.Combine(Path.GetDirectoryName(path)!, name.Name + ".dll");
            return File.Exists(dependency) ? LoadFromAssemblyPath(dependency) : null;
        }
    }
}
