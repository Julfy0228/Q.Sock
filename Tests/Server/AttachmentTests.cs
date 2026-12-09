using NUnit.Framework;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class AttachmentTests
{
    [Test]
    public async Task AttachmentOfAnotherUserIsRejectedOnSend()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();

        await ApiAssert.Status(400, () =>
            messages.Send(seed.Chat, seed.Guest.Id, new() { ClientOperationId = Guid.NewGuid(), AttachmentIds = [seed.File] })
        );
    }

    [Test]
    public async Task UsedAttachmentCannotBeAttachedAgain()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();

        await messages.Send(
            seed.Chat,
            seed.Owner.Id,
            new() { ClientOperationId = Guid.NewGuid(), Text = "план занятия", AttachmentIds = [seed.File] }
        );

        await ApiAssert.Status(400, () =>
            messages.Send(
                seed.Chat,
                seed.Owner.Id,
                new() { ClientOperationId = Guid.NewGuid(), AttachmentIds = [seed.File] }
            )
        );
    }

    [Test]
    public async Task HistoryReturnsSingleAttachmentEvenIfListedTwice()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();

        var id = await messages.Send(
            seed.Chat,
            seed.Owner.Id,
            new() { ClientOperationId = Guid.NewGuid(), Text = "план занятия", AttachmentIds = [seed.File, seed.File] }
        );

        var history = await messages.History(seed.Chat, seed.Guest.Id, search: "план");

        Assert.That(history, Has.Length.EqualTo(1), "Поиск должен вернуть одно сообщение.");
        Assert.That(history[0].Id, Is.EqualTo(id), "Поиск должен вернуть отправленное сообщение.");
        Assert.That(history[0].Attachments.Single().Id, Is.EqualTo(seed.File),
            "Повтор вложения не должен дублироваться в истории.");
    }
}
