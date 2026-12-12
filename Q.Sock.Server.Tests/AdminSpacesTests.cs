using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class AdminSpacesTests : ServerFixture
{
    private AdminSpacesController Admin(Guid id) => As(new AdminSpacesController(Db, Access, Messenger), id);

    [Test]
    public async Task AdminOutsideSpaceCanManageMembersWithoutJoining()
    {
        var owner = await AddUser("owner");
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        var id = CreatedId(await Spaces(owner.Id).Create(new NamedRequest { Name = "Space" }));
        Fails(403, () => Admin(member.Id).Detail(id));
        await Admin(admin.Id).Detail(id);
        await Admin(admin.Id).Rename(id,new NamedRequest { Name = "Renamed" });
        await Admin(admin.Id).SetMember(id,member.Id,new("moderator"));
        var channel = await Db.Chats.SingleAsync(c => c.SpaceId == id);
        Assert.That((await Db.ChatParticipants.FindAsync(channel.Id,member.Id))!.Role,Is.EqualTo("moderator"));
        Assert.That(await Db.SpaceMembers.AnyAsync(m => m.SpaceId == id && m.UserId == admin.Id),Is.False);
        Fails(409, () => Admin(admin.Id).RemoveMember(id,owner.Id));
        await Admin(admin.Id).RemoveMember(id,member.Id);
        Db.ChangeTracker.Clear();
        Assert.That((await Db.ChatParticipants.FindAsync(channel.Id,member.Id))!.Active,Is.False);
        Assert.That((await Db.Spaces.FindAsync(id))!.Name,Is.EqualTo("Renamed"));
        Assert.That(await Db.AuditLog.CountAsync(a => a.ActorId == admin.Id),Is.EqualTo(3));
    }

    [Test]
    public async Task AdminCannotRenameChannelFromAnotherSpace()
    {
        var owner = await AddUser("owner");
        var admin = await AddUser("admin",admin:true);
        var a = CreatedId(await Spaces(owner.Id).Create(new NamedRequest {Name="A"}));
        var b = CreatedId(await Spaces(owner.Id).Create(new NamedRequest {Name="B"}));
        var channel = await Db.Chats.SingleAsync(c => c.SpaceId == b);
        Fails(404, () => Admin(admin.Id).RenameChannel(a,channel.Id,new NamedRequest {Name="Wrong"}));
        await Admin(admin.Id).RenameChannel(b,channel.Id,new NamedRequest {Name="Correct"});
        Assert.That(channel.Name,Is.EqualTo("Correct"));
    }

    [Test]
    public async Task TransferOwnershipUpdatesSpaceAndChannelRolesAndProtectsNewOwner()
    {
        var owner = await AddUser("owner");
        var admin = await AddUser("admin",admin:true);
        var next = await AddUser("nextowner");
        var outsider = await AddUser("outsider");
        var blocked = await AddUser("blocked");
        var id = CreatedId(await Spaces(owner.Id).Create(new NamedRequest {Name="Space"}));
        var controller = Admin(admin.Id);
        await controller.SetMember(id,next.Id,new("member"));
        await controller.SetMember(id,blocked.Id,new("member"));
        blocked.IsSuspended = true;
        await Db.SaveChangesAsync();
        var channel = await Db.Chats.SingleAsync(c => c.SpaceId == id);
        Fails(403, () => Admin(next.Id).TransferOwner(id,new(next.Id)));
        Fails(409, () => controller.TransferOwner(id,new(outsider.Id)));
        Fails(403, () => controller.TransferOwner(id,new(blocked.Id)));
        await controller.TransferOwner(id,new(next.Id));
        Assert.That((await Db.Spaces.FindAsync(id))!.OwnerId,Is.EqualTo(next.Id));
        Assert.That(channel.OwnerId,Is.EqualTo(next.Id));
        Assert.That((await Db.SpaceMembers.FindAsync(id,owner.Id))!.Role,Is.EqualTo("member"));
        Assert.That((await Db.SpaceMembers.FindAsync(id,next.Id))!.Role,Is.EqualTo("owner"));
        Assert.That((await Db.ChatParticipants.FindAsync(channel.Id,next.Id))!.Role,Is.EqualTo("owner"));
        Fails(409, () => controller.RemoveMember(id,next.Id));
        await controller.TransferChannelOwner(id,channel.Id,new(owner.Id));
        Assert.That(channel.OwnerId,Is.EqualTo(owner.Id));
        Assert.That((await Db.ChatParticipants.FindAsync(channel.Id,owner.Id))!.Role,Is.EqualTo("owner"));
        Assert.That((await Db.ChatParticipants.FindAsync(channel.Id,next.Id))!.Role,Is.EqualTo("moderator"));
        Fails(409, () => controller.RemoveMember(id,owner.Id));
        Assert.That(await Db.AuditLog.AnyAsync(a => a.Action == "space.owner.transfer"),Is.True);
        Assert.That(await Db.AuditLog.AnyAsync(a => a.Action == "channel.owner.transfer"),Is.True);
    }

    [Test]
    public async Task AdminRoleEditorValidatesScopeAndDeletesAssignments()
    {
        var owner = await AddUser("owner");
        var admin = await AddUser("admin",admin:true);
        var member = await AddUser("member");
        var id = CreatedId(await Spaces(owner.Id).Create(new NamedRequest {Name="A"}));
        var other = CreatedId(await Spaces(owner.Id).Create(new NamedRequest {Name="B"}));
        var controller = Admin(admin.Id);
        await controller.SetMember(id,member.Id,new("member"));
        Fails(403, () => Admin(member.Id).SaveRole(id,new SpaceRoleInfo {Name="Role",Position=1}));
        Fails(400, () => controller.SaveRole(id,new SpaceRoleInfo {Name="Role",Position=0}));
        var role = await controller.SaveRole(id,new SpaceRoleInfo {Name="Role",Position=1,Color="#123456",CanAdminister=true});
        await controller.AssignRole(id,role.Id,member.Id,new(true));
        Assert.That(await Db.SpaceRoleAssignments.CountAsync(),Is.EqualTo(1));
        Fails(404, () => controller.DeleteRole(other,role.Id));
        role.Name = "Renamed";
        role.CanAdminister = false;
        await controller.SaveRole(id,role);
        Assert.That((await Db.SpaceRoles.FindAsync(id,role.Id))!.CanAdminister,Is.False);
        await controller.DeleteRole(id,role.Id);
        Db.ChangeTracker.Clear();
        Assert.That(await Db.SpaceRoles.CountAsync(),Is.Zero);
        Assert.That(await Db.SpaceRoleAssignments.CountAsync(),Is.Zero);
        Assert.That(await Db.AuditLog.AnyAsync(a=>a.Action=="space.role.delete"),Is.True);
    }
}
