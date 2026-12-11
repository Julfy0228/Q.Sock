using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class MessagingTests : ServerFixture
{
    [Test]
    public async Task CreatingDirectChatInBothDirectionsReturnsTheSameChat()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var first = await Chats(alice.Id).CreateChat(new CreateChat { Type = "direct", UserIds = [bob.Id, bob.Id] });
        var second = await Chats(bob.Id).CreateChat(new CreateChat { Type = "direct", UserIds = [alice.Id] });

        Assert.That(CreatedId(second), Is.EqualTo(CreatedId(first)));
        Assert.That(await Db.ChatParticipants.CountAsync(), Is.EqualTo(2));
        Fails(403, () => Chats(alice.Id).Rename(CreatedId(first), new NamedRequest { Name = "Личный" }));
    }

    [TestCase("invalid")]
    [TestCase("room")]
    [TestCase("channel")]
    [TestCase("direct")]
    public async Task InvalidChatRequestsAreRejected(string type)
    {
        var alice = await AddUser("alice");
        Fails(400, () => Chats(alice.Id).CreateChat(new CreateChat { Type = type, Name = "Общий" }));
        Assert.That(await Db.Chats.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task GroupAvatarUsesUpToThreeOtherActiveMembersInStableOrder()
    {
        var owner = await AddUser("owner");
        var ada = await AddUser("ada", display: "Ада");
        var bob = await AddUser("bob");
        var chris = await AddUser("chris");
        var dana = await AddUser("dana");
        var suspended = await AddUser("aaron", suspended: true);
        var inactive = await AddUser("abby");
        ada.AvatarVersion = Guid.NewGuid();
        var group = await AddChat(owner, "group", dana, chris, suspended, inactive, ada, bob);
        (await Db.ChatParticipants.FindAsync(group.Id, inactive.Id))!.Active = false;
        await Db.SaveChangesAsync();

        var chat = ((IEnumerable<ChatInfo>)await Chats(owner.Id).Chats()).Single();
        Assert.That(chat.AvatarMembers.Select(member => member.UserId), Is.EqualTo(new[] { ada.Id, bob.Id, chris.Id }));
        Assert.That(chat.AvatarMembers[0].Name, Is.EqualTo("Ада"));
        Assert.That(chat.AvatarMembers[0].AvatarVersion, Is.EqualTo(ada.AvatarVersion));
    }

    [Test]
    public async Task SearchHandleIgnoresCaseAndProfileDisplaysIndependentName()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bobby", display: "Боб 🐱");
        var found = (await Chats(alice.Id).Users("@BoBBY")) as Array;

        Assert.That(found, Has.Length.EqualTo(1));
        var result = System.Text.Json.JsonSerializer.SerializeToElement(found!.GetValue(0));
        Assert.That(result.GetProperty("Id").GetGuid(), Is.EqualTo(bob.Id));
        Assert.That(result.GetProperty("DisplayName").GetString(), Is.EqualTo("Боб 🐱"));
    }

    [Test]
    public async Task RetryingOperationDoesNotDuplicateMessagesAndReuseInOtherChatIsRejected()
    {
        var sender = await AddUser("alice");
        var first = await AddChat(sender, "group");
        var second = await AddChat(sender, "group");
        var request = new SendMessageRequest { Text = "  hello  ", ClientOperationId = Guid.NewGuid() };

        var id = await Messenger.Send(first.Id, sender.Id, request);
        Assert.That(await Messenger.Send(first.Id, sender.Id, request), Is.EqualTo(id));
        Fails(409, () => Messenger.Send(second.Id, sender.Id, request));
        Assert.That((await Db.Messages.SingleAsync()).Text, Is.EqualTo("hello"));
    }

    [TestCase(0, 0, true)]
    [TestCase(1, 0, false)]
    [TestCase(2001, 0, true)]
    [TestCase(1, 11, true)]
    public async Task InvalidMessagesNeverEnterHistory(int length, int attachments, bool withOperation)
    {
        var sender = await AddUser("alice");
        var chat = await AddChat(sender, "group");
        Fails(400, () => Messenger.Send(chat.Id, sender.Id, new SendMessageRequest
        {
            Text = new string('a', length),
            ClientOperationId = withOperation ? Guid.NewGuid() : Guid.Empty,
            AttachmentIds = Enumerable.Range(0, attachments).Select(_ => Guid.NewGuid()).ToArray(),
        }));
        Assert.That(await Db.Messages.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task VoiceRoomDoesNotAcceptTextAndCannotUseForeignDiscussionChannel()
    {
        var alice = await AddUser("alice");
        var space = CreatedId(await Spaces(alice.Id).Create(new NamedRequest { Name = "Дом" }));
        var otherSpace = CreatedId(await Spaces(alice.Id).Create(new NamedRequest { Name = "Студия" }));
        var foreign = await Db.Chats.SingleAsync(chat => chat.SpaceId == otherSpace);
        var own = await Db.Chats.SingleAsync(chat => chat.SpaceId == space);

        var request = new CreateChat { Type = "room", Name = "Звонки", SpaceId = space };
        Fails(400, () => Chats(alice.Id).CreateChat(request));
        request.DiscussionChannelId = foreign.Id;
        Fails(400, () => Chats(alice.Id).CreateChat(request));
        request.DiscussionChannelId = own.Id;
        var room = CreatedId(await Chats(alice.Id).CreateChat(request));
        Fails(400, () => Messenger.Send(room, alice.Id, Draft("Hello")));
        Fails(409, () => Chats(alice.Id).DeleteChat(own.Id));
    }

    [Test]
    public async Task HistoryReturnsReplyAndReceiptsButOmitsOtherUsersOperationId()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var chat = await AddChat(alice, "group", bob);
        var source = await Messenger.Send(chat.Id, alice.Id, Draft("Начало"));
        var reply = await Messenger.Send(chat.Id, bob.Id, new SendMessageRequest
        {
            Text = "Ответ", ClientOperationId = Guid.NewGuid(), ReplyToMessageId = source,
        });
        await Chats(alice.Id).Read(chat.Id);
        await Chats(alice.Id).Read(chat.Id);

        var history = await Messenger.History(chat.Id, alice.Id);
        Assert.That(history.Select(message => message.Id), Is.EqualTo(new[] { source, reply }));
        Assert.That(history[1].ReplyTo?.Preview, Is.EqualTo("Начало"));
        Assert.That(history[1].ClientOperationId, Is.Null);
        Assert.That(history[1].ReadCount, Is.EqualTo(1));
        Assert.That(await Messenger.MessageOffset(chat.Id, alice.Id, source), Is.EqualTo(1));
    }

    [Test]
    public async Task ReplyCannotCrossChatsOrReferToDeletedMessage()
    {
        var alice = await AddUser("alice");
        var first = await AddChat(alice, "group");
        var second = await AddChat(alice, "group");
        var source = await Messenger.Send(first.Id, alice.Id, Draft("Hello"));
        var draft = Draft("Ответ");
        draft.ReplyToMessageId = source;

        Fails(404, () => Messenger.Send(second.Id, alice.Id, draft));
        await Chats(alice.Id).DeleteMessage(source);
        Fails(404, () => Messenger.Send(first.Id, alice.Id, draft));
    }

    [Test]
    public async Task SearchFiltersMentionsByExactHandleAndNeverIncludesOtherChats()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var chat = await AddChat(alice, "group", bob);
        var privateChat = await AddChat(bob, "group");
        var match = await Messenger.Send(chat.Id, bob.Id, Draft("Смотри @Alice, https://example.test"));
        await Messenger.Send(chat.Id, bob.Id, Draft("Смотри @alice123, https://example.test"));
        await Messenger.Send(privateChat.Id, bob.Id, Draft("Смотри @alice, https://example.test"));

        var found = await Messenger.Search(alice.Id, new MessageSearch
        {
            AuthorId = bob.Id, Mention = "@ALICE", Text = "СМОТРИ", Has = "link",
        });
        Assert.That(found.Select(message => message.Id), Is.EqualTo(new[] { match }));
        Fails(403, () => Messenger.Search(alice.Id, new MessageSearch { ChatId = privateChat.Id }));
        Fails(400, () => Messenger.Search(alice.Id, new MessageSearch { Has = "invalid" }));
    }

    [Test]
    public async Task AuthorMayEditAndOwnerCanModerateButRegularMemberCannotDeleteAnotherMessage()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var chat = await AddChat(alice, "group", bob);
        var original = await Messenger.Send(chat.Id, alice.Id, Draft("Original"));
        var reply = await Messenger.Send(chat.Id, bob.Id, Draft("Reply"));
        Fails(403, () => Chats(bob.Id).Edit(original, Draft("Changed")));
        Fails(403, () => Chats(bob.Id).DeleteSelectedMessages(chat.Id, new DeleteMessagesRequest([reply, original])));
        var edit = await Chats(alice.Id).Edit(original, Draft("  Updated "));
        Assert.That(edit, Is.TypeOf<NoContentResult>());
        Assert.That((await Messenger.History(chat.Id, bob.Id)).Single(message => message.Id == original).Text, Is.EqualTo("Updated"));
        await Chats(alice.Id).DeleteSelectedMessages(chat.Id, new DeleteMessagesRequest([reply, original]));
        Assert.That(await Messenger.History(chat.Id, bob.Id), Is.Empty);
    }

    [Test]
    public async Task PinIsIdempotentAndUnpinKeepsMessageInHistory()
    {
        var alice = await AddUser("alice");
        var chat = await AddChat(alice, "group");
        var id = await Messenger.Send(chat.Id, alice.Id, Draft("Важное"));
        var actions = Chats(alice.Id);
        await actions.Pin(id);
        await actions.Pin(id);
        Assert.That((await actions.Pins(chat.Id)).Single().Id, Is.EqualTo(id));
        Assert.That(await Db.Messages.CountAsync(message => message.IsSystem), Is.EqualTo(1));
        await actions.Unpin(id);
        Assert.That(await actions.Pins(chat.Id), Is.Empty);
        Assert.That(await Db.Messages.AnyAsync(message => message.Id == id && message.DeletedAtUtc == null), Is.True);
    }

    [Test]
    public async Task OnlyTheUploaderCanAttachAFileAndForwardCopiesTheReference()
    {
        var alice = await AddUser("alice", display: "Алиса");
        var bob = await AddUser("bob");
        var chat = await AddChat(alice, "group", bob);
        var destination = await AddChat(bob, "group");
        var file = new AttachmentEntity
        {
            Id = Guid.NewGuid(), ChatId = chat.Id, UploadedBy = alice.Id, StorageKey = "file", Name = "report.txt",
        };
        Db.Attachments.Add(file);
        await Db.SaveChangesAsync();
        var draft = Draft("");
        draft.AttachmentIds = [file.Id, file.Id];

        Fails(400, () => Messenger.Send(chat.Id, bob.Id, draft));
        var id = await Messenger.Send(chat.Id, alice.Id, draft);
        var source = (await Db.Messages.FindAsync(id))!;
        var operation = Guid.NewGuid();
        var copyId = await Messenger.Forward(source, destination.Id, bob.Id, operation);
        Assert.That(await Messenger.Forward(source, destination.Id, bob.Id, operation), Is.EqualTo(copyId));
        var copy = (await Messenger.History(destination.Id, bob.Id)).Single();
        Assert.That(copy.ForwardedFrom, Is.EqualTo("Алиса"));
        Assert.That(copy.Attachments.Single().Id, Is.Not.EqualTo(file.Id));
        Assert.That((await Db.Attachments.FindAsync(copy.Attachments.Single().Id))!.StorageKey, Is.EqualTo(file.StorageKey));
    }

    private static SendMessageRequest Draft(string text) => new() { Text = text, ClientOperationId = Guid.NewGuid() };
}
