using NUnit.Framework;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class AccessTests
{
    [Test]
    public async Task ChatAccessIsDeniedToOutsiderAndManagementToNonOwner()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();
        var access = fixture.Get<AccessService>();
        var outsider = await fixture.AddUser("outsider");

        await ApiAssert.Status(403, () => messages.History(seed.Chat, outsider.Id));
        await ApiAssert.Status(403, () => access.ManageChat(seed.Chat, seed.Guest.Id));
    }
}
