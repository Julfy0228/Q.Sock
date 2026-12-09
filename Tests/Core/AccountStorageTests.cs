using NUnit.Framework;
using Q.Sock.Core;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class AccountStorageTests
{
    [Test]
    public async Task UnreadableStorageAllowsNewTemporaryLogin()
    {
        var unreadableAccounts = new SessionFallbackAccountRepository(
            new UnavailableAccountStorage { ReadFails = true }
        );

        Assert.That((await unreadableAccounts.LoadAsync()), Is.Empty,
            "Отказ чтения хранилища должен разрешать новый временный вход.");
        Assert.That(unreadableAccounts.SessionOnly, Is.True,
            "Отказ чтения хранилища должен разрешать новый временный вход.");
    }

    [Test]
    public async Task UnavailableStorageEnablesTemporarySession()
    {
        var unavailable = new UnavailableAccountStorage();
        var temporaryAccounts = new SessionFallbackAccountRepository(unavailable);
        await temporaryAccounts.LoadAsync();
        var temporary = new SavedAccount { UserName = "Fixture", AccessToken = "synthetic-token" };

        await temporaryAccounts.SaveAsync([temporary]);

        Assert.That(temporaryAccounts.SessionOnly, Is.True,
            "Отказ защищённого хранилища должен включать временный сеанс.");
    }

    [Test]
    public async Task TemporarySessionDoesNotRepeatWritesToUnavailableStorage()
    {
        var unavailable = new UnavailableAccountStorage();
        var temporaryAccounts = new SessionFallbackAccountRepository(unavailable);
        await temporaryAccounts.LoadAsync();
        var temporary = new SavedAccount { UserName = "Fixture", AccessToken = "synthetic-token" };

        await temporaryAccounts.SaveAsync([temporary]);
        await temporaryAccounts.SaveAsync([temporary]);

        Assert.That(unavailable.Saves, Is.EqualTo(1),
            "Временный сеанс не должен повторно обращаться к недоступному хранилищу.");
    }

    [Test]
    public async Task TemporarySessionKeepsTokenInMemory()
    {
        var unavailable = new UnavailableAccountStorage();
        var temporaryAccounts = new SessionFallbackAccountRepository(unavailable);
        await temporaryAccounts.LoadAsync();
        var temporary = new SavedAccount { UserName = "Fixture", AccessToken = "synthetic-token" };
        await temporaryAccounts.SaveAsync([temporary]);

        Assert.That(
            (await temporaryAccounts.LoadAsync()).Single().AccessToken,
            Is.EqualTo(temporary.AccessToken),
            "Временный сеанс потерял токен в памяти."
        );
    }

    [Test]
    public async Task TemporaryTokensDoNotSurviveNewApplicationInstance()
    {
        var unavailable = new UnavailableAccountStorage();
        var temporaryAccounts = new SessionFallbackAccountRepository(unavailable);
        await temporaryAccounts.LoadAsync();
        var temporary = new SavedAccount { UserName = "Fixture", AccessToken = "synthetic-token" };
        await temporaryAccounts.SaveAsync([temporary]);

        var newInstance = new SessionFallbackAccountRepository(unavailable);

        Assert.That(await newInstance.LoadAsync(), Is.Empty,
            "Временные токены не должны переживать новый экземпляр приложения."
        );
    }
}
