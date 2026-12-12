using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class AdminAccountsTests : ServerFixture
{
    private AdminAccountsController Admin(Guid id) => As(new AdminAccountsController(Db, Access, Users, Hub), id);

    [Test]
    public async Task AdminCanCreateAndRenameAccountButMemberCannot()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        Fails(403, () => Admin(member.Id).Create(new("newuser", "New user", "Example password")));
        await Admin(admin.Id).Create(new("NewUser", "New user", "Example password"));
        var created = await Db.Users.SingleAsync(u => u.UserName == "newuser");
        Assert.That(created.Role, Is.EqualTo(UserRole.User));
        Assert.That(await Users.CheckPasswordAsync(created, "Example password"), Is.True);
        await Admin(admin.Id).UpdateProfile(created.Id, new("renamed", "Renamed user"));
        Assert.That(created.UserName, Is.EqualTo("renamed"));
        Assert.That(created.DisplayName, Is.EqualTo("Renamed user"));
        Assert.That(await Db.AuditLog.CountAsync(a => a.ActorId == admin.Id), Is.EqualTo(2));
    }

    [Test]
    public async Task PasswordResetInvalidatesOldPasswordAndSessions()
    {
        var admin = await AddUser("admin", admin: true);
        await Admin(admin.Id).Create(new("member", "Member", "Original password"));
        var member = await Db.Users.SingleAsync(u => u.UserName == "member");
        var session = await Tokens.CreateSessionAsync(member, "pc", "PC");
        Fails(403, () => Admin(member.Id).ResetPassword(admin.Id, new("Unauthorized password")));
        await Admin(admin.Id).ResetPassword(member.Id, new("Replacement password"));
        Assert.That(await Users.CheckPasswordAsync(member, "Original password"), Is.False);
        Assert.That(await Users.CheckPasswordAsync(member, "Replacement password"), Is.True);
        Assert.That(await Db.DeviceSessions.AsNoTracking().Where(s => s.Id == session.SessionId)
            .Select(s => s.RevokedAtUtc).SingleAsync(), Is.Not.Null);
        Assert.That(await Db.AuditLog.AnyAsync(a => a.Action == "user.password.reset" && a.ActorId == admin.Id), Is.True);
    }

    [Test]
    public async Task AdminCanDeleteAnotherAccountAfterPromotingItsReplacement()
    {
        var oldAdmin = await AddUser("oldadmin", admin: true);
        var replacement = await AddUser("replacement");
        var originalSession = await Tokens.CreateSessionAsync(oldAdmin, "pc", "PC");

        Fails(403, () => Admin(replacement.Id).Delete(oldAdmin.Id));
        Fails(409, () => Admin(oldAdmin.Id).Delete(oldAdmin.Id));
        await As(new AdminUsersController(Db, Access, Hub), oldAdmin.Id)
            .UpdateAccess(replacement.Id, new(UserRole.Admin, false));
        await Admin(replacement.Id).Delete(oldAdmin.Id);

        Assert.That(await Db.Users.AnyAsync(user => user.Id == oldAdmin.Id), Is.False);
        Assert.That(await Db.DeviceSessions.AnyAsync(session => session.Id == originalSession.SessionId), Is.False);
        Assert.That(await Db.AuditLog.AnyAsync(row => row.Action == "user.delete" && row.ActorId == replacement.Id), Is.True);
    }

    [Test]
    public async Task AccountDeletionPreservesOwnedSpaces()
    {
        var admin = await AddUser("admin", admin: true);
        var owner = await AddUser("owner");
        var spaceId = Guid.NewGuid();
        Db.Spaces.Add(new() { Id = spaceId, Name = "Space to preserve", OwnerId = owner.Id });
        await Db.SaveChangesAsync();

        Fails(409, () => Admin(admin.Id).Delete(owner.Id));

        Assert.That(await Db.Users.AnyAsync(user => user.Id == owner.Id), Is.True);
        Assert.That(await Db.Spaces.AnyAsync(space => space.Id == spaceId && space.OwnerId == owner.Id), Is.True);
        Assert.That(await Db.AuditLog.AnyAsync(row => row.Action == "user.delete"), Is.False);
    }

    [Test]
    public async Task RegistrationAndUploadPolicyDefaultsComeFromConfiguration()
    {
        Configuration["Policy:RegistrationMode"] = "InviteOnly";
        Configuration["Policy:MaxUploadMb"] = "40";

        var configured = await Access.Policy();
        Assert.That(configured.RegistrationMode, Is.EqualTo(RegistrationMode.InviteOnly));
        Assert.That(configured.MaxUploadMb, Is.EqualTo(40));

        Db.Settings.Add(new() { Id = "policy", Json = """{"RegistrationMode":0,"MaxUploadMb":20}""" });
        await Db.SaveChangesAsync();
        var saved = await Access.Policy();
        Assert.That(saved.RegistrationMode, Is.EqualTo(RegistrationMode.Closed));
        Assert.That(saved.MaxUploadMb, Is.EqualTo(20));
    }
}
