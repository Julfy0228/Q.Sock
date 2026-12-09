using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Signaling;

[TestFixture]
[Category("Integration")]
internal sealed class MessageDeliveryTests
{
    [Test]
    public async Task NewMessageIsDeliveredToParticipantInRealtime()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var directId = direct.GetProperty("id").GetGuid();
        var changes = Channel.CreateUnbounded<JsonElement>();
        using var changeSubscription = bob.Client.Connection!.On<JsonElement>(
            "Changed",
            change => changes.Writer.TryWrite(change)
        );

        var message = await alice.Client.Post<JsonElement>(
            $"api/chats/{directId}/messages",
            new SendMessageRequest { Text = "Realtime delivery", ClientOperationId = Guid.NewGuid() }
        );

        using var deliveryDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        JsonElement notification;
        do
        {
            notification = await changes.Reader.ReadAsync(deliveryDeadline.Token);
        } while (notification.GetProperty("kind").GetString() != "message");
        Assert.That(
            notification.GetProperty("chatId").GetGuid() == directId
                && notification.GetProperty("value").GetProperty("id").GetGuid()
                    == message.GetProperty("id").GetGuid(),
            "Участник чата должен сразу получить событие нового сообщения."
        );
    }

    [Test]
    public async Task PersonalChatIsNamedAfterPeer()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var directId = direct.GetProperty("id").GetGuid();

        Assert.That(
            (await alice.Client.Get<ChatInfo[]>("api/chats")).Single(chat => chat.Id == directId).Name
                == bob.Profile.UserName,
            "Название личного чата должно показывать собеседника."
        );
    }

    [Test]
    public async Task OffsetNavigationLeadsToOriginalMessage()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var directId = direct.GetProperty("id").GetGuid();
        var message = await alice.Client.Post<JsonElement>(
            $"api/chats/{directId}/messages",
            new SendMessageRequest { Text = "A first message", ClientOperationId = Guid.NewGuid() }
        );
        var originalId = message.GetProperty("id").GetGuid();
        await alice.Client.Post<JsonElement>(
            $"api/chats/{directId}/messages",
            new SendMessageRequest { Text = "A later message", ClientOperationId = Guid.NewGuid() }
        );

        var offset = await bob.Client.Get<int>($"api/chats/{directId}/messages/{originalId}/offset");
        var original = await bob.Client.Get<ChatMessage[]>($"api/chats/{directId}/messages?offset={offset}");

        Assert.That(offset == 1 && original.Single().Id == originalId,
            "Переход из поиска должен приводить к исходному сообщению.");
    }
}
