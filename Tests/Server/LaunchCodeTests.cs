using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class LaunchCodeTests
{
    [Test]
    public async Task LaunchCodesAreSingleUseHashedAndExpiring()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var db = fixture.Get<ChatDbContext>();
        var payload = new LaunchPayload(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        var code = await LaunchCodes.Create(db, payload);
        var stored = await db.LaunchNonces.AsNoTracking().SingleAsync();
        Assert.That(code, Has.Length.EqualTo(64), "Код входа должен быть 64-символьным.");
        Assert.That(stored.Id, Is.EqualTo("code:" + LaunchCodes.Hash(code)),
            "Код входа должен храниться только в хешированном виде.");
        Assert.That(stored.Id, Does.Not.Contain(code),
            "Код входа должен храниться только в хешированном виде.");

        Assert.That(await LaunchCodes.Consume(db, code), Is.EqualTo(payload),
            "Одноразовый вход должен вернуть исходные данные.");
        await ApiAssert.Status(401, () => LaunchCodes.Consume(db, code));

        var expired = await LaunchCodes.Create(db, payload);
        await db.LaunchNonces.Where(row => row.Id == "code:" + LaunchCodes.Hash(expired))
            .ExecuteUpdateAsync(change => change.SetProperty(
                row => row.ExpiresAtUtc,
                DateTime.UtcNow.AddMinutes(-1)
            ));
        await ApiAssert.Status(401, () => LaunchCodes.Consume(db, expired));
    }
}
