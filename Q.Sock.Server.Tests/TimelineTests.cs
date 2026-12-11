using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class TimelineTests : ServerFixture
{
    [Test]
    public async Task HistoryWalksBothDirectionsUsingStableCursorsIncludingDeletedCursorRows()
    {
        var user = await AddUser("alice");
        var chat = await AddChat(user, "group");
        var time = DateTimeOffset.UtcNow;
        var rows = Enumerable.Range(1, 125).Select(index => Record(index, chat, user, time)).ToArray();
        Db.Messages.AddRange(rows);
        await Db.SaveChangesAsync();

        var latest = await Messenger.Timeline(chat.Id, user.Id);
        Assert.That(latest.Items.Select(item => item.Id), Is.EqualTo(rows[85..].Select(item => item.Id)));
        Assert.That(latest.Next, Is.Null);
        Assert.That(latest.Previous, Is.EqualTo(rows[85].Id));
        rows[85].DeletedAtUtc = DateTime.UtcNow;
        await Db.SaveChangesAsync();

        var previous = await Messenger.Timeline(chat.Id, user.Id, before: latest.Previous);
        Assert.That(previous.Items.Select(item => item.Id), Is.EqualTo(rows[45..85].Select(item => item.Id)));
        var around = await Messenger.Timeline(chat.Id, user.Id, around: rows[30].Id);
        Assert.That(around.Items.Select(item => item.Id), Is.EqualTo(rows[10..50].Select(item => item.Id)));
        var next = await Messenger.Timeline(chat.Id, user.Id, after: around.Next);
        Assert.That(next.Items.Select(item => item.Id), Is.EqualTo(rows[50..91].Where(item => item.DeletedAtUtc == null).Select(item => item.Id)));
        Fails(404, () => Messenger.Timeline(chat.Id, user.Id, around: rows[85].Id));
        Fails(400, () => Messenger.Timeline(chat.Id, user.Id, before: rows[0].Id, after: rows[1].Id));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task SearchReturnsEveryMatchingMessageExactlyOnceAcrossPages(bool oldest)
    {
        var user = await AddUser("alice");
        var chat = await AddChat(user, "group");
        var time = DateTimeOffset.UtcNow;
        var rows = Enumerable.Range(1, 91).Select(index => Record(index, chat, user, time.AddSeconds(index / 10))).ToArray();
        Db.Messages.AddRange(rows);
        await Db.SaveChangesAsync();

        var request = new MessageSearch { Text = "marker", ChatId = chat.Id, Oldest = oldest };
        var first = await Messenger.SearchPage(user.Id, request, null);
        var second = await Messenger.SearchPage(user.Id, request, first.Next);
        var third = await Messenger.SearchPage(user.Id, request, second.Next);
        Assert.That(first.Items, Has.Length.EqualTo(40));
        Assert.That(second.Items, Has.Length.EqualTo(40));
        Assert.That(third.Items, Has.Length.EqualTo(11));
        Assert.That(third.Next, Is.Null);
        var order = oldest ? rows.OrderBy(item => item.SentAt).ThenByDescending(item => item.Id)
            : rows.OrderByDescending(item => item.SentAt).ThenByDescending(item => item.Id);
        Assert.That(first.Items.Concat(second.Items).Concat(third.Items).Select(item => item.Id),
            Is.EqualTo(order.Select(item => item.Id)));
    }

    [Test]
    public async Task SnapshotRequiresChatMembershipAndReturnsOnlyVisibleRequestedMessages()
    {
        var owner = await AddUser("alice");
        var outsider = await AddUser("outside");
        var chat = await AddChat(owner, "group");
        var second = await AddChat(owner, "group");
        var time = DateTimeOffset.UtcNow;
        var visible = Record(1, chat, owner, time);
        var deleted = Record(2, chat, owner, time);
        deleted.DeletedAtUtc = DateTime.UtcNow;
        var foreign = Record(3, second, owner, time);
        Db.Messages.AddRange(visible, deleted, foreign);
        await Db.SaveChangesAsync();

        var requested = new[] { visible.Id, deleted.Id, foreign.Id };
        var snapshot = await Messenger.MessageSnapshot(chat.Id, owner.Id, requested);
        Assert.That(snapshot.Select(item => item.Id), Is.EqualTo(new[] { visible.Id }));
        Fails(403, () => Messenger.MessageSnapshot(chat.Id, outsider.Id, requested));
    }

    private static MessageEntity Record(int index, ChatEntity chat, UserEntity sender, DateTimeOffset time) =>
        new() { Id = new Guid(index, 0, 0, new byte[8]), ChatId = chat.Id, SenderId = sender.Id, Text = "marker", SentAt = time };
}
