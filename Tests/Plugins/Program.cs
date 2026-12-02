using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Q.Sock.Server.Modules;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tests.Plugins;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        var source =
            args.FirstOrDefault() ?? "Q.Sock.Plugins.Moodle/bin/Debug/net10.0/Q.Sock.Plugins.Moodle.dll";
        var bytes = await File.ReadAllBytesAsync(source);
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var package = new PluginPackage
        {
            Id = "moodle",
            Version = "1.1.0",
            Target = "avalonia",
            Title = "Планирование занятий",
            Slot = "lesson-planning",
            Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            PublisherKey = Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo()),
            AssetUrl = "/api/ui/plugins/assets/moodle/avalonia/test",
        };
        Sign(package, publisher);
        var preferences = new MemoryPreferences();
        var trust = new PublisherTrustStore(preferences);
        var loader = new TrustedPluginLoader(trust);
        var server = new Uri("https://module-test.example/");
        Check(!HasModule(), "Тестовый модуль не должен входить в зависимости приложения.");
        await Denied(() => loader.Load(server, package, bytes));
        Check(!HasModule(), "Модуль был загружен до подтверждения издателя.");
        await trust.Trust(server, package);
        await using var loaded = await loader.Load(server, package, bytes);
        Check(loaded.Instance.Id == "moodle", "Не удалось создать реальный отдельно собранный модуль.");
        Check(loaded.Instance.GetType().BaseType == typeof(ClientPlugin), "Контракт дублируется между контекстами загрузки.");
        Check(loaded.Instance.Version == package.Version, "Версия плагина не совпала с манифестом.");
        await Denied(() => loader.Load(new Uri("https://another-server.example/"), package, bytes));
        var title = package.Title;
        package.Title += " подмена";
        await Invalid(() => loader.Load(server, package, bytes));
        package.Title = title;
        var altered = bytes.ToArray();
        altered[^1] ^= 1;
        await Invalid(() => loader.Load(server, package, altered));
        var signature = package.Signature;
        package.Signature = "";
        await Invalid(() => loader.Load(server, package, bytes));
        package.Signature = signature;

        var directory = Path.Combine("artifacts", "plugin-tests", Guid.NewGuid().ToString("N"));
        var cache = new FilePluginCache(directory);
        var handler = new ModuleHandler(bytes);
        await using var client = new MessengerClient(server.AbsoluteUri, handler);
        client.Restore(
            new AuthResponse
            {
                AccessToken = "synthetic-test-token",
                RefreshToken = "synthetic-refresh",
                ExpiresAtUtc = DateTime.UtcNow.AddHours(1),
            }
        );
        var installer = new ClientPluginInstaller(cache, trust);
        var pendingTrust = new PublisherTrustStore(new MemoryPreferences());
        var declined = await new ClientPluginInstaller(cache, pendingTrust).Install(client, package, candidate =>
        {
            Check(candidate.Id == package.Id, "Запрос доверия должен показать устанавливаемый модуль.");
            return Task.FromResult(false);
        });
        Check(
            declined is null && !await pendingTrust.IsTrusted(server, package) &&
            await cache.Read(PluginCacheKeys.Server(server), PluginCacheKeys.Package(package)) is null,
            "Отказ должен оставить модуль неустановленным и не сохранять доверие."
        );
        var downloadsBeforeInstall = handler.Downloads;
        await using var installed =
            await installer.Install(
                client,
                package,
                _ => throw new InvalidOperationException("Повторное доверие не должно запрашиваться.")
            ) ?? throw new InvalidOperationException("Пакет не установлен.");
        Check(handler.Downloads == downloadsBeforeInstall + 1, "Первый пакет должен скачиваться с сервера.");
        await using var cached = await installer.Install(client, package, _ => Task.FromResult(false));
        Check(
            cached is not null && handler.Downloads == downloadsBeforeInstall + 1,
            "Повторный запуск должен использовать проверенный кэш."
        );

        var serverKey = PluginCacheKeys.Server(server);
        var key = PluginCacheKeys.Package(package);
        await cache.Write(serverKey, key, "corrupted cache"u8.ToArray());
        await using var repaired = await installer.Install(client, package, _ => Task.FromResult(false));
        Check(repaired is not null && handler.Downloads == downloadsBeforeInstall + 2, "Испорченный кэш должен загружаться заново.");
        await cache.Write(serverKey, "obsolete", bytes);
        var anotherKey = PluginCacheKeys.Server(new Uri("https://another-server.example/"));
        await cache.Write(anotherKey, "another", bytes);
        await cache.Prune(serverKey, [key]);
        Check(
            await cache.Read(serverKey, "obsolete") is null
                && await cache.Read(anotherKey, "another") is not null,
            "Очистка должна удалять только устаревшие пакеты текущего сервера."
        );
        package.Version = "99.0.0";
        Sign(package, publisher);
        await Invalid(() => loader.Load(server, package, bytes));
        package.Version = loaded.Instance.Version;
        Sign(package, publisher);
        await using var update = await loader.Load(server, package, bytes);
        Check(
            update.Instance.GetType().Assembly != loaded.Instance.GetType().Assembly,
            "Обновление должно загружаться в отдельный контекст."
        );
        var fixturePath = args.ElementAtOrDefault(1)
            ?? "Tests/PluginFixture/bin/Debug/net10.0/PluginFixture.dll";
        var fixtureBytes = await File.ReadAllBytesAsync(fixturePath);
        var fixtureFolder = Directory.CreateDirectory(Path.Combine(directory, "server"));
        await File.WriteAllBytesAsync(Path.Combine(fixtureFolder.FullName, "fixture.dll"), fixtureBytes);
        var registry = ModuleRegistry.Load(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ServerPlugins:Directory"] = fixtureFolder.FullName }).Build());
        Check(registry.Modules.Select(module => (module.Id, module.Version)).OrderBy(module => module.Id)
            .SequenceEqual(new[] { ("first-server", "3.4.0"), ("second-server", "4.5.0") }),
            "Оба серверных модуля должны загрузиться из одной DLL.");

        package.Sha256 = Convert.ToHexString(SHA256.HashData(fixtureBytes));
        foreach (var (id, version) in new[] { ("second-client", "2.3.0"), ("first-client", "1.2.0") })
        {
            package.Id = id;
            package.Version = version;
            Sign(package, publisher);
            await trust.Trust(server, package);
            await using var multiple = await loader.Load(server, package, fixtureBytes);
            Check(multiple.Instance.Id == id && multiple.Instance.Version == version,
                "Загружен чужой клиентский модуль из общей DLL.");
        }
        package.Id = "unknown";
        Sign(package, publisher);
        await trust.Trust(server, package);
        await Invalid(() => loader.Load(server, package, fixtureBytes));

        using var changedPublisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        package.PublisherKey = Convert.ToBase64String(changedPublisher.ExportSubjectPublicKeyInfo());
        Sign(package, changedPublisher);
        await Denied(() => loader.Load(server, package, fixtureBytes));
        Console.WriteLine(
            "PASS: unsigned and untrusted rejection before load, real DLL loading, shared contract, origin isolation, metadata and byte tampering, cache reuse and repair, scoped pruning, updates, publisher rotation and independent discovery of multiple plugins from one assembly."
        );

        static bool HasModule() =>
            AppDomain
                .CurrentDomain.GetAssemblies()
                .Any(assembly => assembly.GetName().Name == "Q.Sock.Plugins.Moodle");

        static void Sign(PluginPackage package, ECDsa publisher) =>
            package.Signature = Convert.ToBase64String(
                publisher.SignData(
                    package.SigningPayload(),
                    HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation
                )
            );

        static void Check(bool value, string message)
        {
            if (!value)
                throw new InvalidOperationException(message);
        }

        static async Task Denied(Func<Task<LoadedClientPlugin>> action)
        {
            try
            {
                await using var result = await action();
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
            throw new InvalidOperationException("Неодобренный модуль получил право запуска.");
        }

        static async Task Invalid(Func<Task<LoadedClientPlugin>> action)
        {
            try
            {
                await using var result = await action();
            }
            catch (InvalidDataException)
            {
                return;
            }
            throw new InvalidOperationException("Подменённый модуль прошёл проверку.");
        }
    }
}
