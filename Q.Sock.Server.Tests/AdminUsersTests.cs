using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public sealed class AdminUsersTests : ServerFixture
{
    [TestCase("{\"role\":1}")]
    [TestCase("{\"isSuspended\":false}")]
    public void AccessChangeRequiresBothFields(string json)
    {
        Assert.Throws<System.Text.Json.JsonException>(() =>
            System.Text.Json.JsonSerializer.Deserialize<AdminUsersController.AccessChange>(json,System.Text.Json.JsonSerializerOptions.Web));
    }

    private AdminUsersController Admin(Guid id) => As(new AdminUsersController(Db, Access, Hub), id);

    [Test]
    public async Task OnlyAdminsCanReadOrChangeUsersAndLastAdminIsProtected()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        Fails(403, () => Admin(member.Id).Users());
        Fails(403, () => Admin(member.Id).UpdateAccess(admin.Id, new(UserRole.User, false)));
        Fails(409, () => Admin(admin.Id).UpdateAccess(admin.Id, new(UserRole.User, false)));
        Fails(409, () => Admin(admin.Id).UpdateAccess(admin.Id, new(UserRole.Admin, true)));
        Fails(400, () => Admin(admin.Id).UpdateAccess(member.Id, new((UserRole)99, false)));
        var page = JsonSerializer.Serialize(await Admin(admin.Id).Users("member"));
        Assert.That(page, Does.Contain("member"));
        Assert.That(page, Does.Not.Contain("PasswordHash").And.Not.Contain("SecurityStamp"));
    }

    [Test]
    public async Task AccessChangesRevokeSessionsAndWriteAudit()
    {
        var admin = await AddUser("admin", admin: true);
        var member = await AddUser("member");
        var session = await Tokens.CreateSessionAsync(member, "pc", "PC");
        await Admin(admin.Id).UpdateAccess(member.Id, new(UserRole.User, true));
        Assert.That((await Db.Users.FindAsync(member.Id))!.IsSuspended, Is.True);
        Assert.That(await Db.DeviceSessions.AsNoTracking().Where(s => s.Id == session.SessionId)
            .Select(s => s.RevokedAtUtc).SingleAsync(), Is.Not.Null);
        Assert.That(await Db.AuditLog.AnyAsync(row => row.ActorId == admin.Id && row.Action == "user.access.update"), Is.True);
    }
}
