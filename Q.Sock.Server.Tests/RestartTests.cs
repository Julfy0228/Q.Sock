using Microsoft.Extensions.Hosting;
using Moq;
using Q.Sock.Server.Controllers;

namespace Q.Sock.Server.Tests;

public sealed class RestartTests : ServerFixture
{
    [Test]
    public async Task RestartRequiresAdminAndAnActiveManagedInstance()
    {
        var user = await AddUser("user");
        var admin = await AddUser("admin", admin: true);
        var lifetime = new Mock<IHostApplicationLifetime>();
        var controller = new AdminRestartController(Db, Access, lifetime.Object);
        Fails(403, () => As(controller, user.Id).Restart(new(Guid.Empty)));
        Fails(409, () => As(controller, admin.Id).Restart(new(Guid.Empty)));
        lifetime.Verify(x => x.StopApplication(), Times.Never);
    }
}
