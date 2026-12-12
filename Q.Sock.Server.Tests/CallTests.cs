using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Moq;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class CallTests : ServerFixture
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task GroupCallOnlyRingsSelectedOrNonExcludedEligiblePeers(bool ringAll)
    {
        var owner = await AddUser("owner");
        var selected = await AddUser("selected");
        var excluded = await AddUser("excluded");
        var blocked = await AddUser("blocked");
        var suspended = await AddUser("suspended", suspended: true);
        var outsider = await AddUser("outsider");
        var chat = await AddChat(owner, "group", selected, excluded, blocked, suspended);
        (await Db.ChatParticipants.FindAsync(chat.Id, blocked.Id))!.CanConnect = false;
        await Db.SaveChangesAsync();

        using var http = new HttpClient(new EmptyMediaServer());
        var service = Service(http);
        var start = await service.Start(owner.Id, new CallRequest
        {
            ChatId = chat.Id, RingAll = ringAll,
            RingUserIds = [selected.Id, blocked.Id, suspended.Id, outsider.Id, owner.Id],
            ExcludedUserIds = [excluded.Id],
        });
        Clients.Verify(clients => clients.Users(It.Is<IReadOnlyList<string>>(ids =>
            ids.SequenceEqual(new[] { selected.Id.ToString() }))), Times.Once);
        Client.Verify(proxy => proxy.SendCoreAsync("IncomingCall", It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.That(start.ChatId, Is.EqualTo(chat.Id));
        Assert.That(await Db.Calls.CountAsync(), Is.EqualTo(1));
    }

    [TestCase("direct", 1)]
    [TestCase("room", 0)]
    public async Task DirectCallAlwaysRingsAndVoiceRoomDoesNotRing(string type, int expected)
    {
        var owner = await AddUser("owner");
        var peer = await AddUser("peer");
        Guid chatId;
        if (type == "room")
        {
            var space = CreatedId(await Spaces(owner.Id).Create(new NamedRequest { Name = "Space" }));
            var text = await Db.Chats.SingleAsync();
            await Spaces(owner.Id).Add(space, peer.Id, new MemberUpdate());
            chatId = CreatedId(await Chats(owner.Id).CreateChat(new CreateChat
            {
                SpaceId = space, Type = "room", Name = "Room", DiscussionChannelId = text.Id,
            }));
        }
        else chatId = (await AddChat(owner, type, peer)).Id;
        using var http = new HttpClient(new EmptyMediaServer());
        await Service(http).Start(owner.Id, new CallRequest { ChatId = chatId, RingAll = false, ExcludedUserIds = [peer.Id] });
        Clients.Verify(clients => clients.Users(It.Is<IReadOnlyList<string>>(ids => ids.Count == expected)), Times.Once);
    }

    [Test]
    public async Task DisabledMediaAndTextChannelRefuseCalls()
    {
        var owner = await AddUser("owner");
        var text = await AddChat(owner, "channel");
        using var http = new HttpClient(new EmptyMediaServer());
        var service = Service(http);
        Fails(400, () => service.Start(owner.Id, new CallRequest { ChatId = text.Id }));
        Configuration["LiveKit:Url"] = null;
        Fails(503, () => service.Start(owner.Id, new CallRequest { ChatId = text.Id }));
        Assert.That(await Db.Calls.CountAsync(), Is.Zero);
    }

    [Test]
    public async Task JoinUsesCurrentRestrictionsAndRejoiningDoesNotDuplicateParticipant()
    {
        var owner = await AddUser("owner");
        var peer = await AddUser("peer");
        var outsider = await AddUser("outside");
        var chat = await AddChat(owner, "group", peer);
        (await Db.ChatParticipants.FindAsync(chat.Id, peer.Id))!.CanShare = false;
        await Db.SaveChangesAsync();
        using var http = new HttpClient(new EmptyMediaServer());
        var service = Service(http);
        var call = await service.Start(owner.Id, new CallRequest { ChatId = chat.Id });
        var peerPrincipal = Principal(peer.Id, Guid.NewGuid());

        Fails(403, () => service.Join(call.Id, Principal(outsider.Id, Guid.NewGuid()), default));
        var first = await service.Join(call.Id, peerPrincipal, default);
        await service.Join(call.Id, peerPrincipal, default);
        Assert.That(await Db.CallParticipants.CountAsync(), Is.EqualTo(1));
        Assert.That(first.Url, Does.StartWith("wss://"));
        using (var claims = Claims(first))
            Assert.That(Sources(claims), Does.Not.Contain("screen_share"));
        Fails(403, () => service.Moderate(call.Id, peer.Id, owner.Id, "deafen"));
        await service.Moderate(call.Id, owner.Id, peer.Id, "deafen");
        using var restricted = Claims(await service.Join(call.Id, peerPrincipal, default));
        var permissions = restricted.RootElement.GetProperty("video");
        Assert.That(permissions.GetProperty("canSubscribe").GetBoolean(), Is.False);
        Assert.That(Sources(restricted), Does.Not.Contain("microphone"));
        await service.Moderate(call.Id, owner.Id, peer.Id, "allow-sound");
        using var restored = Claims(await service.Join(call.Id, peerPrincipal, default));
        Assert.That(Sources(restored), Does.Contain("microphone"));
    }

    [Test]
    public async Task AdminCanEndPrivateCallWithoutMembershipAndAuditOnlyOnce()
    {
        var owner = await AddUser("owner");
        var peer = await AddUser("peer");
        var admin = await AddUser("admin", admin:true);
        var outsider = await AddUser("outsider");
        var chat = await AddChat(owner, "direct", peer);
        using var http = new HttpClient(new EmptyMediaServer());
        var media = new LiveKitService(http, Configuration);
        var presence = new CallPresence();
        var service = new CallService(Db, Access, Messenger, Hub, presence, media);
        var call = await service.Start(owner.Id, new CallRequest { ChatId = chat.Id });
        AdminCallsController Controller(Guid actor) => As(new AdminCallsController(Db, Access, service, presence, media), actor);
        Fails(403, () => Controller(outsider.Id).List());
        Fails(403, () => Controller(owner.Id).End(call.Id));
        Fails(400, () => Controller(admin.Id).List("invalid"));
        var live = JsonSerializer.SerializeToElement(await Controller(admin.Id).List());
        Assert.That(live.GetProperty("total").GetInt32(), Is.EqualTo(1));
        var row = live.GetProperty("items")[0];
        Assert.That(row.GetProperty("Id").GetGuid(), Is.EqualTo(call.Id));
        Assert.That(row.TryGetProperty("Title", out _), Is.False);
        Assert.That(row.TryGetProperty("OrganizerId", out _), Is.False);
        await Controller(admin.Id).End(call.Id);
        await Controller(admin.Id).End(call.Id);
        Assert.That(await Db.Calls.Where(c => c.Id == call.Id).Select(c => c.Status).SingleAsync(), Is.EqualTo("ended"));
        Assert.That(await Db.AuditLog.CountAsync(a => a.Action == "call.admin.end"), Is.EqualTo(1));
        var ended = JsonSerializer.SerializeToElement(await Controller(admin.Id).List("ended"));
        Assert.That(ended.GetProperty("total").GetInt32(), Is.EqualTo(1));
    }

    [Test]
    public void MediaStateCombinesFlagsAcrossMultipleSessions()
    {
        var first = new CallMediaState(true, true, true, false, false, true);
        var second = new CallMediaState(false, false, false, true, true, false);
        Assert.That(first.Merge(second), Is.EqualTo(new CallMediaState(false, false, true, true, true, true)));
    }

    private CallService Service(HttpClient http) =>
        new(Db, Access, Messenger, Hub, new CallPresence(), new LiveKitService(http, Configuration));

    private static JsonDocument Claims(CallJoinInfo call) => JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(call.Token.Split('.')[1]));

    private static IEnumerable<string?> Sources(JsonDocument claims) =>
        claims.RootElement.GetProperty("video").GetProperty("canPublishSources").EnumerateArray().Select(source => source.GetString());

    private sealed class EmptyMediaServer : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.Content.Headers.ContentType = new("application/protobuf");
            return Task.FromResult(response);
        }
    }
}
