using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class MessageTests
{
    [Test]
    public async Task MessageTextIsTrimmedAndSearchMatches()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();

        var id = await messages.Send(
            seed.Chat,
            seed.Owner.Id,
            new() { ClientOperationId = Guid.NewGuid(), Text = "  план занятия  ", AttachmentIds = [seed.File, seed.File] }
        );

        var history = await messages.History(seed.Chat, seed.Guest.Id, search: "план");
        Assert.That(history, Has.Length.EqualTo(1), "Поиск должен найти отправленное сообщение.");
        Assert.That(history[0].Text, Is.EqualTo("план занятия"),
            "Поиск должен вернуть исправленный текст.");
        Assert.That((await messages.History(seed.Chat, seed.Guest.Id, offset: 1)), Is.Empty,
            "Смещение должно исключить первую запись.");
        Assert.That((await messages.History(seed.Chat, seed.Guest.Id, search: "другой запрос")), Is.Empty,
            "Несовпадающие сообщения не должны попадать в выдачу.");
        _ = id;
    }

    [Test]
    public async Task SendIsIdempotentForSameClientOperation()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var other = await fixture.AddChat(seed.Owner, seed.Guest);
        var messages = fixture.Get<MessengerService>();
        var request = new SendMessageRequest
        {
            ClientOperationId = Guid.NewGuid(),
            Text = "план занятия",
            AttachmentIds = [seed.File, seed.File],
        };

        var id = await messages.Send(seed.Chat, seed.Owner.Id, request);

        Assert.That(await messages.Send(seed.Chat, seed.Owner.Id, request), Is.EqualTo(id),
            "Повтор операции должен вернуть тот же ID.");
        await ApiAssert.Status(409, () => messages.Send(other, seed.Owner.Id, request));
    }

    [Test]
    public async Task WhitespaceOnlyMessageIsRejected()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var messages = fixture.Get<MessengerService>();

        await ApiAssert.Status(400, () =>
            messages.Send(seed.Chat, seed.Owner.Id, new() { ClientOperationId = Guid.NewGuid(), Text = "  " })
        );
    }

    [Test]
    public async Task WriteRestrictionKeepsReadAccess()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var seed = await ServerSeed.ChatWithAttachment(fixture);
        var db = fixture.Get<ChatDbContext>();
        var messages = fixture.Get<MessengerService>();
        await messages.Send(
            seed.Chat,
            seed.Owner.Id,
            new() { ClientOperationId = Guid.NewGuid(), Text = "план занятия" }
        );

        var member = await db.ChatParticipants.FindAsync(seed.Chat, seed.Guest.Id)
            ?? throw new InvalidOperationException("Участник отсутствует.");
        member.CanWrite = false;
        await db.SaveChangesAsync();

        await ApiAssert.Status(403, () =>
            messages.Send(seed.Chat, seed.Guest.Id, new() { ClientOperationId = Guid.NewGuid(), Text = "blocked" })
        );
        Assert.That((await messages.History(seed.Chat, seed.Guest.Id)), Has.Length.EqualTo(1),
            "Ограничение записи должно сохранять чтение.");
    }
}
