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
}
