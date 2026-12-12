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
}
