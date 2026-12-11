using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class FileAndPresenceTests : ServerFixture
{
    [TestCase("snap.png", "image/png", null, "image")]
    [TestCase("snap.png", "image/png", "file", "file")]
    [TestCase("notes.txt", "text/plain", null, "file")]
    [TestCase("voice.webm", "audio/webm;codecs=opus", "voice", "voice")]
    [TestCase("song.mp3", "application/octet-stream", null, "music")]
    public async Task UploadClassifiesAttachmentAndDownloadChecksMembership(string name, string type, string? hint, string kind)
    {
        var owner = await AddUser("alice");
        var peer = await AddUser("bob");
        var outsider = await AddUser("outside");
        var chat = await AddChat(owner, "group", peer);
        var controller = Chats(owner.Id);
        using var upload = new MemoryStream([1, 2, 3]);
        var file = await controller.Upload(chat.Id, FormFile(upload, name, type), hint);
        Assert.That(file.Kind, Is.EqualTo(kind));
        Fails(403, () => Chats(peer.Id).Download(file.Id));
        Fails(403, () => Chats(outsider.Id).Download(file.Id));

        var downloaded = (PhysicalFileResult)await controller.Download(file.Id);
        Assert.That(downloaded.FileDownloadName, Is.EqualTo(name));
        Assert.That(downloaded.EntityTag, Is.Not.Null);
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("private, no-cache"));
        Assert.That(await File.ReadAllBytesAsync(downloaded.FileName), Is.EqualTo(new byte[] { 1, 2, 3 }));
        await Messenger.Send(chat.Id, owner.Id, new SendMessageRequest { AttachmentIds = [file.Id], ClientOperationId = Guid.NewGuid() });
        Assert.That(await Chats(peer.Id).Download(file.Id), Is.TypeOf<PhysicalFileResult>());
    }

    [Test]
    public async Task PhotoGalleryOnlyContainsImagesInVisibleMessagesAndLimitsPage()
    {
        var owner = await AddUser("alice");
        var outsider = await AddUser("outside");
        var chat = await AddChat(owner, "group");
        var start = DateTimeOffset.UtcNow.AddMinutes(-60);
        var gallery = new List<Guid>();

        for (var index = 0; index < 43; index++)
        {
            var message = new MessageEntity
            {
                Id = Guid.NewGuid(), SenderId = owner.Id, ChatId = chat.Id, Text = "", SentAt = start.AddSeconds(index),
                DeletedAtUtc = index == 1 ? DateTime.UtcNow : null,
            };
            var attachment = new AttachmentEntity
            {
                Id = Guid.NewGuid(), MessageId = message.Id, ChatId = chat.Id, UploadedBy = owner.Id,
                Name = $"{index}.png", Kind = "image",
            };
            if (index != 1)
                gallery.Add(attachment.Id);
            Db.Messages.Add(message);
            Db.Attachments.Add(attachment);
        }

        await Db.SaveChangesAsync();
        var photos = As(new MessengerPhotosController(Db, Access), owner.Id);
        var result = await photos.Get(chat.Id, gallery[21], default);
        Assert.That(result.Items.Select(item => item.Id), Is.EqualTo(gallery.Skip(1)));
        Assert.That(result.HasPrevious, Is.True);
        Assert.That(result.HasNext, Is.False);
        Fails(404, () => photos.Get(chat.Id, Guid.NewGuid(), default));
        Fails(403, () => As(new MessengerPhotosController(Db, Access), outsider.Id).Get(chat.Id, gallery[21], default));
    }

    [Test]
    public async Task AvatarRequiresPngAndOldVersionCannotBeFetchedAfterRemoval()
    {
        var user = await AddUser("alice");
        var controller = Avatars(user.Id);
        using var wrong = new MemoryStream(new byte[64]);
        Fails(400, () => controller.Set(FormFile(wrong, "wrong.png", "image/png"), default));
        using var png = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR42mNgAAAAAgAB4iG8MwAAAABJRU5ErkJggg=="));
        await controller.Set(FormFile(png, "avatar.png", "image/png"), default);
        var version = (await Db.Users.SingleAsync()).AvatarVersion!.Value;

        var result = (FileContentResult)await controller.GetImage(user.Id, version);
        Assert.That(result.ContentType, Is.EqualTo("image/png"));
        await controller.Remove();
        Assert.That(await controller.GetImage(user.Id, version), Is.TypeOf<NotFoundResult>());
    }

    [Test]
    public async Task PresenceIsVisibleOnlyInSharedChatsAndTracksMultipleConnections()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var outsider = await AddUser("outside");
        await AddChat(alice, "group", bob);
        Assert.That(Presence.Connect("first", bob.Id)?.IsOnline, Is.True);
        Assert.That(Presence.Connect("second", bob.Id), Is.Null);
        Assert.That(Presence.Disconnect("first"), Is.Null);

        var controller = As(new PresenceController(Db, Presence), alice.Id);
        var rows = await controller.Read([bob.Id, outsider.Id]);
        Assert.That(rows.Single().UserId, Is.EqualTo(bob.Id));
        Assert.That(rows.Single().IsOnline, Is.True);
        Assert.That(Presence.TryPublishTyping(bob.Id), Is.True);
        Assert.That(Presence.TryPublishTyping(bob.Id), Is.False);
        Assert.That(Presence.Disconnect("second")?.IsOnline, Is.False);
        Assert.That(Presence.OnlineUsers(), Is.Empty);
        Fails(400, () => controller.Read(new Guid[101]));
    }

    private static FormFile FormFile(Stream source, string name, string type) =>
        new(source, 0, source.Length, "file", name) { Headers = new HeaderDictionary(), ContentType = type };
}
