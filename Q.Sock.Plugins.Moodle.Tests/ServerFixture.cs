using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Moq;
using Q.Sock.Server.Data;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Modules.Moodle;
using Q.Sock.Server.Services;

namespace Q.Sock.Plugins.Moodle.Tests;

public abstract class ServerFixture
{
    private SqliteConnection connection = null!;
    private ChatDbContext server = null!;
    private MoodleDbContext moodle = null!;

    internal MoodleDbContext Db => moodle;
    protected ChatDbContext Server => server;
    protected MessengerService Messenger { get; private set; } = null!;

    [SetUp]
    public async Task SetUp()
    {
        connection = new SqliteConnection("Data Source=:memory:;Foreign Keys=True");
        await connection.OpenAsync();
        server = new ChatDbContext(new DbContextOptionsBuilder<ChatDbContext>()
            .UseSqlite(connection).Options);
        await server.Database.MigrateAsync();
        moodle = new MoodleDbContext(new DbContextOptionsBuilder<MoodleDbContext>()
            .UseSqlite(connection, options => options.MigrationsHistoryTable(MoodleDbContext.MigrationsHistory))
            .Options);
        await moodle.MigrateAsync(default);

        var client = new Mock<IClientProxy>();
        client.Setup(proxy => proxy.SendCoreAsync(It.IsAny<string>(), It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var clients = new Mock<IHubClients>();
        clients.Setup(group => group.Groups(It.IsAny<IReadOnlyList<string>>())).Returns(client.Object);
        clients.Setup(group => group.Users(It.IsAny<IReadOnlyList<string>>())).Returns(client.Object);
        clients.Setup(group => group.Group(It.IsAny<string>())).Returns(client.Object);
        clients.Setup(group => group.User(It.IsAny<string>())).Returns(client.Object);
        var hub = new Mock<IHubContext<ChatHub>>();
        hub.SetupGet(context => context.Clients).Returns(clients.Object);
        Messenger = new MessengerService(server, new AccessService(server), hub.Object, new UserPresence());
    }

    [TearDown]
    public async Task TearDown()
    {
        await moodle.DisposeAsync();
        await server.DisposeAsync();
        await connection.DisposeAsync();
    }

    protected async Task<PluginUserRow> AddUser(string name, bool admin = false)
    {
        var user = new PluginUserRow
        {
            Id = Guid.NewGuid(), UserName = name, NormalizedUserName = name.ToUpperInvariant(),
            DisplayName = name, IsAdmin = admin,
        };
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    protected static void Fails(int status, AsyncTestDelegate action) =>
        Assert.That(Assert.ThrowsAsync<ApiException>(action)!.Status, Is.EqualTo(status));
}
