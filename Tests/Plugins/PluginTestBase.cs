using System.Security.Cryptography;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tests.Plugins;

/// <summary>
/// Общая подготовка плагинных тестов: реальные байты отдельного Moodle-модуля,
/// подписанный пакет и хранилище доверия. Пути к сборкам вычисляются от корня
/// репозитория, поэтому тесты не зависят от рабочей директории процесса.
/// </summary>
internal abstract class PluginTestBase
{
    protected byte[] Bytes = null!;
    protected PluginPackage Package = null!;
    protected ECDsa Publisher = null!;
    protected PublisherTrustStore Trust = null!;
    protected TrustedPluginLoader Loader = null!;
    protected readonly Uri Server = new("https://module-test.example/");

    [SetUp]
    public void SetUpPluginContext()
    {
        Bytes = File.ReadAllBytes(PluginTestEnvironment.MoodlePluginDll);
        Publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Package = new PluginPackage
        {
            Id = "moodle",
            Version = "1.1.0",
            Target = "avalonia",
            Title = "Планирование занятий",
            Slot = "lesson-planning",
            Sha256 = Convert.ToHexString(SHA256.HashData(Bytes)),
            PublisherKey = Convert.ToBase64String(Publisher.ExportSubjectPublicKeyInfo()),
            AssetUrl = "/api/ui/plugins/assets/moodle/avalonia/test",
        };
        Sign(Package, Publisher);
        Trust = new PublisherTrustStore(new MemoryPreferences());
        Loader = new TrustedPluginLoader(Trust);
    }

    [TearDown]
    public void TearDownPluginContext()
    {
        Publisher?.Dispose();
    }

    protected static void Sign(PluginPackage package, ECDsa publisher)
    {
        package.Signature = Convert.ToBase64String(
            publisher.SignData(
                package.SigningPayload(),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            )
        );
    }

    protected static Task Denied(Func<Task<LoadedClientPlugin>> action)
    {
        Assert.That(
            async () =>
            {
                await using var result = await action();
            },
            Throws.TypeOf<UnauthorizedAccessException>(),
            "Неодобренный модуль получил право запуска."
        );
        return Task.CompletedTask;
    }

    protected static Task Invalid(Func<Task<LoadedClientPlugin>> action)
    {
        Assert.That(
            async () =>
            {
                await using var result = await action();
            },
            Throws.TypeOf<System.IO.InvalidDataException>(),
            "Подменённый модуль прошёл проверку."
        );
        return Task.CompletedTask;
    }
}

internal static class PluginTestEnvironment
{
    public static string RepoRoot { get; } = FindRepoRoot();

    public static string MoodlePluginDll =>
        Environment.GetEnvironmentVariable("QSOCK_MOODLE_PLUGIN_DLL")
        ?? Path.Combine(
            RepoRoot,
            "Q.Sock.Plugins.Moodle",
            "bin",
            "Debug",
            "net10.0",
            "Q.Sock.Plugins.Moodle.dll"
        );

    public static string PluginFixtureDll =>
        Environment.GetEnvironmentVariable("QSOCK_PLUGIN_FIXTURE_DLL")
        ?? Path.Combine(
            RepoRoot,
            "Tests",
            "PluginFixture",
            "bin",
            "Debug",
            "net10.0",
            "PluginFixture.dll"
        );

    /// <summary>Временная папка с очисткой; заменяет прежний каталог artifacts/plugin-tests.</summary>
    public static TempDirectory CreateTempDirectory(string name)
    {
        var root = Path.Combine(Path.GetTempPath(), "qsock-plugin-tests", name, Guid.NewGuid().ToString("N"));
        return new TempDirectory(root);
    }

    internal sealed class TempDirectory(string path) : IDisposable
    {
        public string Path { get; } = path;

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch (DirectoryNotFoundException) { }
            catch (IOException) { }
        }
    }

    private static string FindRepoRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(System.IO.Path.Combine(directory.FullName, "Q.Sock.slnx")))
            directory = directory.Parent;
        if (directory is null)
            throw new InvalidOperationException(
                "Не найден корень репозитория Q.Sock (Q.Sock.slnx) от каталога "
                + AppContext.BaseDirectory
            );
        return directory.FullName;
    }
}
