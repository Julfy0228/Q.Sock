using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Modules;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class ServerOperationsTests : ServerFixture
{
    [Test]
    public async Task BootstrapCreatesOnlyOneConfiguredServerAdminAndAllowsPasswordLogin()
    {
        Configuration["Bootstrap:AdminUser"] = " InitialAdmin ";
        Configuration["Bootstrap:AdminPassword"] = "Fixture password";
        await DatabaseBootstrap.Initialize(Services);
        Configuration["Bootstrap:AdminUser"] = "OtherAdmin";
        await DatabaseBootstrap.Initialize(Services);
        var admin = await Db.Users.SingleAsync();

        Assert.That(admin.UserName, Is.EqualTo("initialadmin"));
        Assert.That(admin.Role, Is.EqualTo(UserRole.Admin));
        Assert.That(await Users.CheckPasswordAsync(admin, "Fixture password"), Is.True);
    }

    [Test]
    public async Task BootstrapRequiresTheMatchingPasswordForExistingUserPromotion()
    {
        var user = new UserEntity { Id = Guid.NewGuid(), UserName = "owner", DisplayName = "Owner" };
        Assert.That((await Users.CreateAsync(user, "Account password")).Succeeded, Is.True);
        Configuration["Bootstrap:AdminUser"] = user.UserName;
        Configuration["Bootstrap:AdminPassword"] = "Wrong password";
        Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseBootstrap.Initialize(Services));
        Assert.That(user.Role, Is.EqualTo(UserRole.User));
        Configuration["Bootstrap:AdminPassword"] = "Account password";
        await DatabaseBootstrap.Initialize(Services);
        Assert.That(user.Role, Is.EqualTo(UserRole.Admin));
    }

    [Test]
    public async Task ProfileChangePreservesUserIdAndRejectsDuplicateCaseInsensitiveLogin()
    {
        var owner = await AddUser("alice");
        await AddUser("bob");
        var profile = new ProfileUpdateRequest { UserName = " Alice2 ", DisplayName = " Алиса 🐱 ", AboutMe = " Привет 🐱\nИз Q.Sock " };
        var controller = Chats(owner.Id);
        var result = (OkObjectResult)(await controller.UpdateMe(profile)).Result!;
        var saved = (Profile)result.Value!;
        Assert.That(saved.Id, Is.EqualTo(owner.Id));
        Assert.That(saved.UserName, Is.EqualTo("alice2"));
        Assert.That(saved.DisplayName, Is.EqualTo("Алиса 🐱"));
        Assert.That(saved.AboutMe, Is.EqualTo("Привет 🐱\nИз Q.Sock"));
        profile.AboutMe = null;
        await controller.UpdateMe(profile);
        Assert.That((await controller.PublicProfile(owner.Id)).AboutMe, Is.EqualTo(saved.AboutMe));
        profile.AboutMe = "  ";
        await controller.UpdateMe(profile);
        Assert.That((await controller.PublicProfile(owner.Id)).AboutMe, Is.Empty);
        profile.UserName = "BOB";
        Assert.That((await controller.UpdateMe(profile)).Result, Is.TypeOf<ConflictObjectResult>());
        Assert.That((await Db.Users.AsNoTracking().SingleAsync(user => user.Id == owner.Id)).UserName, Is.EqualTo("alice2"));
    }

    [Test]
    public async Task PublicProfileReturnsOnlySharedChatsAndDistinguishesLegacyDates()
    {
        var viewer = await AddUser("alice");
        var peer = await AddUser("bob", display: "Боб");
        var direct = await AddChat(viewer, "direct", peer);
        var group = await AddChat(viewer, "group", peer);
        await AddChat(peer, "group");
        await AddChat(viewer, "channel", peer);
        var left = await AddChat(viewer, "group", peer);
        (await Db.ChatParticipants.SingleAsync(member => member.ChatId == left.Id && member.UserId == peer.Id)).Active = false;
        await Db.SaveChangesAsync();

        var controller = Chats(viewer.Id);
        var profile = await controller.PublicProfile(peer.Id);
        Assert.That(profile.CommonChats.Select(chat => chat.Id), Is.EquivalentTo(new[] { direct.Id, group.Id }));
        Assert.That(profile.CommonChats.Single(chat => chat.Id == direct.Id).Name, Is.EqualTo("Боб"));
        Assert.That(profile.RegisteredAtUtc?.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(profile.FirstKnownDate, Is.Null);

        peer.RegisteredAtUtc = null;
        await Tokens.CreateSessionAsync(peer, "pc", "PC");
        var session = await Db.DeviceSessions.SingleAsync(row => row.UserId == peer.Id);
        session.CreatedAtUtc = new DateTime(2026, 9, 28, 12, 0, 0, DateTimeKind.Utc);
        await Db.SaveChangesAsync();
        profile = await controller.PublicProfile(peer.Id);
        Assert.That(profile.RegisteredAtUtc, Is.Null);
        Assert.That(profile.FirstKnownDate, Is.EqualTo(new DateOnly(2026, 9, 28)));
    }

    [Test]
    public async Task BackupIsAStandaloneSqliteFileRestrictedToServerAdmin()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        Fails(403, () => Spaces(member.Id).Backup());
        var backup = (FileContentResult)await Spaces(admin.Id).Backup();
        Assert.That(backup.FileDownloadName, Does.EndWith(".db"));
        Assert.That(backup.FileContents.AsSpan(0, 16).ToArray(), Is.EqualTo("SQLite format 3\0"u8.ToArray()));
        Assert.That(await Db.Users.CountAsync(), Is.EqualTo(2));
    }

    [TestCase("missing")]
    [TestCase("foreign")]
    [TestCase("expired")]
    [TestCase("revoked")]
    [TestCase("suspended")]
    public async Task HubFilterAbortsInactiveOrForeignSession(string reason)
    {
        var user = await AddUser("alice", suspended: reason == "suspended");
        var owner = reason == "foreign" ? await AddUser("bob") : user;
        var response = await Tokens.CreateSessionAsync(owner, "pc", "PC");
        var row = await Db.DeviceSessions.SingleAsync();
        if (reason == "expired") row.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        if (reason == "revoked") row.RevokedAtUtc = DateTime.UtcNow;
        await Db.SaveChangesAsync();

        var caller = new Mock<HubCallerContext>();
        caller.SetupGet(context => context.User).Returns(Principal(user.Id, reason == "missing" ? null : response.SessionId));
        var invocation = Invocation(caller.Object);
        var filter = new ActiveSessionHubFilter(Factory);
        Assert.ThrowsAsync<HubException>(async () =>
            await filter.InvokeMethodAsync(invocation, _ => throw new InvalidOperationException("Should never dispatch.")));
        caller.Verify(context => context.Abort(), Times.Once);
    }

    [Test]
    public async Task HubFilterDispatchesActiveSessionAndTranslatesApiErrors()
    {
        var user = await AddUser("alice");
        var response = await Tokens.CreateSessionAsync(user, "pc", "PC");
        var caller = new Mock<HubCallerContext>();
        caller.SetupGet(context => context.User).Returns(Principal(user.Id, response.SessionId));
        var invocation = Invocation(caller.Object);
        var filter = new ActiveSessionHubFilter(Factory);

        Assert.That(await filter.InvokeMethodAsync(invocation, _ => ValueTask.FromResult<object?>("OK")), Is.EqualTo("OK"));
        var error = Assert.ThrowsAsync<HubException>(async () =>
            await filter.InvokeMethodAsync(invocation, _ => throw new ApiException(403, "Denied")));
        Assert.That(error!.Message, Is.EqualTo("Denied"));
        caller.Verify(context => context.Abort(), Times.Never);
    }

    [Test]
    public void ServerModuleRegistrationRespectsConfigurationAndRejectsDuplicates()
    {
        var builder = WebApplication.CreateSlimBuilder([]);
        builder.Configuration["Modules:server-info:Enabled"] = "false";
        builder.AddServerModule<ServerInfoModule>();
        Assert.That(builder.Services.Any(service => service.ServiceType == typeof(ServerModule)), Is.False);
        var disabledRegistry = (PluginRegistry)builder.Services.Single(service => service.ServiceType == typeof(PluginRegistry)).ImplementationInstance!;
        Assert.That(disabledRegistry.Find("server-info")!.Status, Is.EqualTo("disabled"));
        Assert.Throws<InvalidOperationException>(() => builder.AddServerModule<ServerInfoModule>());

        // Runtime registration is immutable; enablement takes effect in a new host.
        builder = WebApplication.CreateSlimBuilder([]);
        builder.Configuration["Modules:server-info:Enabled"] = "true";
        builder.AddServerModule<ServerInfoModule>();
        Assert.That(builder.Services.Single(service => service.ServiceType == typeof(ServerModule)).ImplementationInstance,
            Is.TypeOf<ServerInfoModule>());
        Assert.That(((PluginRegistry)builder.Services.Single(service => service.ServiceType == typeof(PluginRegistry)).ImplementationInstance!).Find("server-info")!.Status, Is.EqualTo("loaded"));
        Assert.Throws<InvalidOperationException>(() => builder.AddServerModule<ServerInfoModule>());
    }

    private HubInvocationContext Invocation(HubCallerContext caller) =>
        new(caller, Services, new ChatHub(Messenger, Presence, Factory), typeof(ChatHub).GetMethod(nameof(ChatHub.SetTyping))!, []);
}
