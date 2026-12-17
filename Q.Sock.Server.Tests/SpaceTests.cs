using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.SignalR;
using Moq;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class SpaceTests : ServerFixture
{
    [Test]
    public async Task CreatingSpaceAddsAndProtectsOwnerAndGeneralChannel()
    {
        var owner = await AddUser("owner");
        var outsider = await AddUser("other");
        var id = CreatedId(await Spaces(owner.Id).Create(new NamedRequest { Name = "  Команда " }));
        Assert.That((await Db.Spaces.SingleAsync()).Name, Is.EqualTo("Команда"));
        Assert.That((await Db.Chats.SingleAsync()).Name, Is.EqualTo("Общий"));
        Assert.That((await Db.SpaceMembers.SingleAsync()).Role, Is.EqualTo("owner"));
        Fails(403, () => Spaces(outsider.Id).Members(id));
        Fails(403, () => Spaces(owner.Id).Remove(id, owner.Id));
    }

    [Test]
    public async Task MemberCanLeaveOnlyTheirOwnMembershipAndCanBeInvitedAgain()
    {
        var owner = await AddUser("owner");
        var member = await AddUser("member");
        var other = await AddUser("other");
        var creator = Spaces(owner.Id);
        var id = CreatedId(await creator.Create(new NamedRequest { Name = "Команда" }));
        await creator.Add(id, member.Id, new MemberUpdate());
        await creator.Add(id, other.Id, new MemberUpdate());
        var channel = await Db.Chats.SingleAsync();

        var self = Spaces(member.Id);
        Fails(403, () => self.Remove(id, other.Id));
        await self.Remove(id, member.Id);
        await self.Remove(id, member.Id);
        Db.ChangeTracker.Clear();
        Fails(403, () => Access.Chat(channel.Id, member.Id));
        Assert.That(await self.Spaces(), Is.Empty);
        Assert.That(await Access.Chat(channel.Id, other.Id), Is.Not.Null);
        await creator.Add(id, member.Id, new MemberUpdate());
        Assert.That(await Access.Chat(channel.Id, member.Id), Is.Not.Null);
    }

    [Test]
    public async Task NotificationsDistinguishDirectRoleAndEverybodyMentions()
    {
        var owner = await AddUser("owner");
        var direct = await AddUser("direct");
        var roleUser = await AddUser("roleuser");
        var regular = await AddUser("regular");
        var controller = Spaces(owner.Id);
        var spaceId = CreatedId(await controller.Create(new NamedRequest { Name = "Команда" }));
        foreach (var user in new[] { direct, roleUser, regular })
            await controller.Add(spaceId, user.Id, new MemberUpdate());
        var role = await controller.SaveRole(spaceId, new SpaceRoleInfo { Name = "Дежурные", MentionId = "Watch", Position = 1 });
        Assert.That(role.MentionId, Is.EqualTo("watch"));
        Fails(409, () => controller.SaveRole(spaceId, new SpaceRoleInfo { Name = "Другие", MentionId = "watch", Position = 2 }));
        await controller.SetRoleAssignment(spaceId, role.Id, roleUser.Id, new(true));

        var notifications = new Dictionary<string, string?>();
        foreach (var user in new[] { direct, roleUser, regular })
        {
            var group = ChatHub.SessionGroup((await Tokens.CreateSessionAsync(user, "pc", "PC")).SessionId);
            var proxy = new Mock<IClientProxy>();
            proxy.Setup(item => item.SendCoreAsync("Changed", It.IsAny<object?[]>(), It.IsAny<CancellationToken>()))
                .Callback((string _, object?[] arguments, CancellationToken _) =>
                {
                    var json = JsonSerializer.SerializeToElement(arguments[0]);
                    notifications[user.UserName!] = json.TryGetProperty("mention", out var mention) ? mention.GetString() : null;
                }).Returns(Task.CompletedTask);
            Clients.Setup(clients => clients.Groups(It.Is<IReadOnlyList<string>>(ids => ids.Count == 1 && ids.Contains(group))))
                .Returns(proxy.Object);
        }
        var chat = await Db.Chats.SingleAsync();
        await Messenger.Send(chat.Id, owner.Id, new SendMessageRequest { Text = "@direct, @watch", ClientOperationId = Guid.NewGuid() });
        Assert.That(notifications["direct"], Is.EqualTo("direct"));
        Assert.That(notifications["roleuser"], Is.EqualTo("role"));
        Assert.That(notifications["regular"], Is.Null);
        notifications.Clear();
        await Messenger.Send(chat.Id, owner.Id, new SendMessageRequest { Text = "@all @direct", ClientOperationId = Guid.NewGuid() });
        Assert.That(notifications["direct"], Is.EqualTo("direct"));
        Client.Verify(proxy => proxy.SendCoreAsync("Changed", It.Is<object?[]>(arguments =>
            arguments[0] != null && arguments[0]!.ToString()!.Contains("mention = all")), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OwnerAndServerAdminCanDeleteImmediatelyIncludingAdminOutsideSpace(bool serverActor)
    {
        var owner = await AddUser("owner");
        var moderator = await AddUser("moderator");
        var admin = await AddUser("admin", admin: true);
        var id = CreatedId(await Spaces(owner.Id).Create(new NamedRequest { Name = "Команда" }));
        var channel = await Db.Chats.SingleAsync();
        await Chats(owner.Id).CreateChat(new CreateChat { SpaceId = id, Type = "room", Name = "Голос", DiscussionChannelId = channel.Id });
        await Spaces(owner.Id).Add(id, moderator.Id, new MemberUpdate { Role = "moderator" });

        Fails(403, () => Spaces(moderator.Id).Delete(id));
        Assert.That((await Spaces(admin.Id).AdminSpaces()).Single().Id, Is.EqualTo(id));
        Fails(403, () => Spaces(moderator.Id).AdminSpaces());
        await Spaces(serverActor ? admin.Id : owner.Id).Delete(id);
        Assert.That(await Db.Spaces.CountAsync(), Is.Zero);
        Assert.That(await Db.Chats.CountAsync(), Is.Zero);
        Assert.That(await Db.SpaceMembers.CountAsync(), Is.Zero);
        Assert.That((await Db.AuditLog.SingleAsync()).Action, Is.EqualTo("space.delete"));
    }

    [Test]
    public async Task AdministrativeRoleIsScopedToActiveMembershipAndCanBeRevoked()
    {
        var owner = await AddUser("owner");
        var delegateUser = await AddUser("delegate");
        var peer = await AddUser("peer");
        var ownerController = Spaces(owner.Id);
        var id = CreatedId(await ownerController.Create(new NamedRequest { Name = "Команда" }));
        var second = CreatedId(await ownerController.Create(new NamedRequest { Name = "Вторая" }));
        await ownerController.Add(id, delegateUser.Id, new MemberUpdate());
        await ownerController.Add(second, delegateUser.Id, new MemberUpdate());
        var role = await ownerController.SaveRole(id, Role(true));
        var channel = await Db.Chats.SingleAsync(chat => chat.SpaceId == id);
        await ownerController.SetRoleAssignment(id, role.Id, delegateUser.Id, new(true));

        var delegated = Spaces(delegateUser.Id);
        Assert.That((await Access.ManageChat(channel.Id, delegateUser.Id)).Id, Is.EqualTo(channel.Id));
        Assert.That(await Access.CanModerateMessages(channel.Id, delegateUser.Id), Is.True);
        Assert.That(((SpaceInfo[])await delegated.Spaces()).Single(space => space.Id == id).CanManageMembers, Is.True);
        Assert.That(((IEnumerable<ChatInfo>)await Chats(delegateUser.Id).Chats()).Single(chat => chat.Id == channel.Id).CanManage, Is.True);
        Fails(403, () => Access.Admin(delegateUser.Id));
        Fails(403, () => delegated.Rename(second, new NamedRequest { Name = "Нет доступа" }));
        Fails(403, () => delegated.Delete(id));
        await delegated.Add(id, peer.Id, new MemberUpdate());
        await delegated.Remove(id, peer.Id);
        Db.ChangeTracker.Clear();
        Fails(403, () => Access.Chat(channel.Id, peer.Id));

        await ownerController.SetRoleAssignment(id, role.Id, delegateUser.Id, new(false));
        Assert.That(await Access.CanModerateMessages(channel.Id, delegateUser.Id), Is.False);
        Fails(403, () => delegated.Rename(id, new NamedRequest { Name = "Нет доступа" }));
    }

    [Test]
    public async Task DelegatedAdminCannotGrantOrChangeAdministrativeRoleOrRestrictAnEqual()
    {
        var owner = await AddUser("owner");
        var delegated = await AddUser("delegated");
        var equal = await AddUser("equal");
        var regular = await AddUser("regular");
        var root = Spaces(owner.Id);
        var space = CreatedId(await root.Create(new NamedRequest { Name = "Проект" }));
        foreach (var member in new[] { delegated, equal, regular })
            await root.Add(space, member.Id, new MemberUpdate());
        var role = await root.SaveRole(space, Role(true));
        await root.SetRoleAssignment(space, role.Id, delegated.Id, new(true));
        await root.SetRoleAssignment(space, role.Id, equal.Id, new(true));
        var manager = Spaces(delegated.Id);
        var channel = await Db.Chats.SingleAsync();

        Fails(403, () => manager.SaveRole(space, Role(true)));
        Fails(403, () => manager.SetRoleAssignment(space, role.Id, regular.Id, new(true)));
        Fails(403, () => manager.SetRoleAssignment(space, role.Id, equal.Id, new(false)));
        Fails(403, () => manager.DeleteRole(space, role.Id));
        Fails(403, () => manager.Remove(space, equal.Id));
        Fails(403, () => Chats(delegated.Id).UpdateMemberPermissions(channel.Id, equal.Id, new(false, null, null, null)));
        var ordinary = await manager.SaveRole(space, new SpaceRoleInfo { Name = "Участники", Position = 2 });
        await manager.SetRoleAssignment(space, ordinary.Id, regular.Id, new(true));
        Fails(403, () => manager.SaveRole(space, new SpaceRoleInfo
        {
            Id = ordinary.Id, Name = ordinary.Name, Position = ordinary.Position, CanAdminister = true,
        }));
        Assert.That(await Db.SpaceRoleAssignments.CountAsync(), Is.EqualTo(3));
    }

    [Test]
    public async Task ReorderingRolesChangesMessageColorByHighestColoredRole()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var controller = Spaces(alice.Id);
        var id = CreatedId(await controller.Create(new NamedRequest { Name = "Команда" }));
        await controller.Add(id, bob.Id, new MemberUpdate());
        var red = await controller.SaveRole(id, new SpaceRoleInfo { Name = "Красная", Position = 2, Color = "#ff0000" });
        var blue = await controller.SaveRole(id, new SpaceRoleInfo { Name = "Синяя", Position = 1, Color = "#0000ff", SeparateSection = true });
        await controller.SetRoleAssignment(id, red.Id, bob.Id, new(true));
        await controller.SetRoleAssignment(id, blue.Id, bob.Id, new(true));
        var chat = (await Db.Chats.SingleAsync()).Id;

        await Messenger.Send(chat, bob.Id, new SendMessageRequest { Text = "Hi", ClientOperationId = Guid.NewGuid() });
        Assert.That((await Messenger.History(chat, alice.Id)).Single().SenderRoleColor, Is.EqualTo(red.Color));
        Fails(409, () => controller.ReorderRoles(id, [red.Id, red.Id]));
        await controller.ReorderRoles(id, [blue.Id, red.Id]);
        Assert.That((await Messenger.History(chat, alice.Id)).Single().SenderRoleColor, Is.EqualTo(blue.Color));
    }

    [Test]
    public async Task RenameAndDeleteSectionMoveExistingChannelWithoutDeletingIt()
    {
        var owner = await AddUser("owner");
        var controller = Spaces(owner.Id);
        var space = CreatedId(await controller.Create(new NamedRequest { Name = "Команда" }));
        var ungrouped = await Db.Chats.SingleAsync();
        await controller.ChangeSection(space, new("create", "Первый", null, null));
        await controller.ChangeSection(space, new("create", "Второй", null, null));
        await controller.ChangeSection(space, new("move", "Первый", "", null));
        Assert.That(await controller.Sections(space), Is.EqualTo(new[] { "Второй", "Первый" }));
        await controller.ChangeSection(space, new("channel", "Первый", null, ungrouped.Id));
        await controller.ChangeSection(space, new("rename", "Первый", "Архив", null));
        Assert.That((await Db.Chats.AsNoTracking().SingleAsync()).Category, Is.EqualTo("Архив"));
        await controller.ChangeSection(space, new("delete", "Архив", null, null));
        Assert.That((await Db.Chats.AsNoTracking().SingleAsync()).Category, Is.Empty);
    }

    [Test]
    public async Task PolicyAndAuditAreReservedForServerAdmin()
    {
        var admin = await AddUser("admin", admin: true);
        var user = await AddUser("user");
        Fails(403, () => Spaces(user.Id).Policy());
        Fails(403, () => Spaces(user.Id).Audit());
        Fails(400, () => Spaces(admin.Id).Policy(new ServerPolicy { MaxUploadMb = 101 }));
        await Spaces(admin.Id).Policy(new ServerPolicy { MaxUploadMb = 42, AllowRegistration = false });
        var policy = await Access.Policy();
        Assert.That(policy.MaxUploadMb, Is.EqualTo(42));
        Assert.That(policy.AllowRegistration, Is.False);
        Assert.That((await Db.AuditLog.SingleAsync()).Action, Is.EqualTo("policy.update"));
    }

    private static SpaceRoleInfo Role(bool administer) =>
        new() { Name = "Администрирование", Position = 1, CanAdminister = administer };
}
