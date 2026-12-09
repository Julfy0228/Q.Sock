using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class CallTests
{
    [Test]
    public async Task CallLifetimeFollowsJoinLeavePermissionsAndCleanup()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var db = fixture.Get<ChatDbContext>();
        var calls = fixture.Get<CallService>();
        var presence = fixture.Get<CallPresence>();
        var owner = await fixture.AddUser("owner");
        var guest = await fixture.AddUser("guest");
        var chat = await fixture.AddChat(owner, guest);

        var call = await calls.Start(owner.Id, new() { ChatId = chat });
        Assert.That((await calls.Start(owner.Id, new() { ChatId = chat })).Id, Is.EqualTo(call.Id),
            "На чат нужен один активный звонок.");

        await calls.Join(call.Id, owner.Id, "owner-connection", Guid.NewGuid());
        await calls.Join(call.Id, guest.Id, "guest-connection", Guid.NewGuid());
        Assert.That(presence.Peers, Has.Count.EqualTo(2), "Оба подключения должны попасть в звонок.");

        await ApiAssert.Status(403, () => calls.End(call.Id, guest.Id));

        await calls.Leave("owner-connection");
        Assert.That(await State(), Is.EqualTo("live"),
            "Выход первого участника не должен завершать звонок.");

        await calls.Leave("guest-connection");
        await calls.Leave("guest-connection");
        db.ChangeTracker.Clear();
        Assert.That(await State(), Is.EqualTo("ended"), "После выхода последнего участника звонок должен закрыться.");
        Assert.That(presence.Peers.IsEmpty && presence.Policies.IsEmpty,
            "После выхода последнего участника разрешения должны закрыться.");

        await ApiAssert.Status(409, () => calls.Join(call.Id, guest.Id, "new-connection", Guid.NewGuid()));

        async Task<string> State() =>
            await db.Calls.Where(item => item.Id == call.Id).Select(item => item.Status).SingleAsync();
    }
}
