using NUnit.Framework;
using Q.Sock.Core.Plugins;

namespace Q.Sock.Tests.Plugins;

/// <summary>
/// Проверки доверия издателю ДО загрузки. Выполняется первым среди плагинных тестов
/// (алфавитный порядок NUnit), поэтому состояние домена ещё чистое.
/// </summary>
[TestFixture]
[Category("Security")]
internal sealed class PluginAdmissionTests : PluginTestBase
{
    [Test]
    public async Task ModuleIsNotLoadedBeforePublisherApproval()
    {
        Assert.That(HasModule(), Is.False,
            "Тестовый модуль не должен входить в зависимости приложения.");

        await Denied(() => Loader.Load(Server, Package, Bytes));

        Assert.That(HasModule(), Is.False,
            "Модуль был загружен до подтверждения издателя.");
    }

    [Test]
    public async Task ChangedPublisherIsNotTrusted()
    {
        await Trust.Trust(Server, Package);
        using var changedPublisher = System.Security.Cryptography.ECDsa.Create(
            System.Security.Cryptography.ECCurve.NamedCurves.nistP256
        );
        Package.PublisherKey = Convert.ToBase64String(changedPublisher.ExportSubjectPublicKeyInfo());
        Sign(Package, changedPublisher);

        await Denied(() => Loader.Load(Server, Package, Bytes));
    }

    private static bool HasModule() =>
        AppDomain
            .CurrentDomain.GetAssemblies()
            .Any(assembly => assembly.GetName().Name == "Q.Sock.Plugins.Moodle");
}
