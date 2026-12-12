using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Tests;

public abstract class ServerFixture
{
    private SqliteConnection connection = null!;
    private ServiceProvider services = null!;
    private AsyncServiceScope scope;
    private TempDirectory storage = null!;
    private IWebHostEnvironment host = null!;

    protected ChatDbContext Db => scope.ServiceProvider.GetRequiredService<ChatDbContext>();
    protected IServiceProvider Services => scope.ServiceProvider;
    protected UserManager<UserEntity> Users => scope.ServiceProvider.GetRequiredService<UserManager<UserEntity>>();
    protected IConfiguration Configuration => scope.ServiceProvider.GetRequiredService<IConfiguration>();
    protected IDbContextFactory<ChatDbContext> Factory => scope.ServiceProvider.GetRequiredService<IDbContextFactory<ChatDbContext>>();
    protected Mock<IHubClients> Clients { get; private set; } = null!;
    protected Mock<IClientProxy> Client { get; private set; } = null!;
    protected IHubContext<ChatHub> Hub { get; private set; } = null!;
    protected UserPresence Presence { get; private set; } = null!;
    protected AccessService Access => new(Db, Configuration);
    protected MessengerService Messenger => new(Db, Access, Hub, Presence);
    protected JwtTokenService Tokens => new(Configuration, Users, Db, Hub);

    protected virtual bool UseFileDatabase => false;

    [SetUp]
    public async Task SetUp()
    {
        storage = new TempDirectory();
        var connectionString = UseFileDatabase
            ? new SqliteConnectionStringBuilder { DataSource = System.IO.Path.Combine(storage.Path, "test.db"), ForeignKeys = true, Pooling = false }.ToString()
            : "Data Source=:memory:;Foreign Keys=True";
        connection = new SqliteConnection(connectionString);
        await connection.OpenAsync();
        var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Directory"] = storage.Path,
            ["Jwt:Key"] = "qsock-test-only-key-with-adequate-length",
            ["Jwt:Issuer"] = "test-issuer",
            ["Jwt:Audience"] = "test-clients",
            ["LiveKit:Url"] = "https://livekit.invalid",
            ["LiveKit:ApiKey"] = "testkey",
            ["LiveKit:ApiSecret"] = "qsock-test-only-fake-livekit-secret",
        });
        var hostStub = new Mock<IWebHostEnvironment>();
        hostStub.SetupGet(stub => stub.ContentRootPath).Returns(storage.Path);
        hostStub.SetupGet(stub => stub.EnvironmentName).Returns("Development");
        host = hostStub.Object;

        var registrations = new ServiceCollection();
        registrations.AddSingleton<IConfiguration>(configuration);
        registrations.AddLogging();
        registrations.AddAuthentication();
        registrations.AddHttpContextAccessor();
        registrations.AddDbContextFactory<ChatDbContext>(options =>
        {
            if (UseFileDatabase) options.UseSqlite(connectionString);
            else options.UseSqlite(connection);
        });
        registrations.AddIdentityCore<UserEntity>(options =>
        {
            options.User.AllowedUserNameCharacters = string.Empty;
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = false;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
        }).AddErrorDescriber<AuthIdentityErrorDescriber>()
            .AddUserValidator<UserNameValidator>()
            .AddEntityFrameworkStores<ChatDbContext>()
            .AddSignInManager();
        services = registrations.BuildServiceProvider();
        scope = services.CreateAsyncScope();
        await Db.Database.MigrateAsync();

        Client = new Mock<IClientProxy>();
        Client.Setup(proxy => proxy.SendCoreAsync(It.IsAny<string>(), It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        Clients = new Mock<IHubClients>();
        Clients.Setup(clients => clients.Groups(It.IsAny<IReadOnlyList<string>>())).Returns(Client.Object);
        Clients.Setup(clients => clients.Users(It.IsAny<IReadOnlyList<string>>())).Returns(Client.Object);
        Clients.Setup(clients => clients.Group(It.IsAny<string>())).Returns(Client.Object);
        Clients.Setup(clients => clients.User(It.IsAny<string>())).Returns(Client.Object);
        var hub = new Mock<IHubContext<ChatHub>>();
        hub.SetupGet(context => context.Clients).Returns(Clients.Object);
        Hub = hub.Object;
        Presence = new UserPresence();
    }

    [TearDown]
    public async Task TearDown()
    {
        await scope.DisposeAsync();
        await services.DisposeAsync();
        await connection.DisposeAsync();
        storage.Dispose();
    }

    protected async Task<UserEntity> AddUser(string name, bool admin = false, bool suspended = false, string? display = null)
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(), UserName = name,
            DisplayName = display ?? name, Role = admin ? UserRole.Admin : UserRole.User, IsSuspended = suspended,
        };
        var result = await Users.CreateAsync(user);
        Assert.That(result.Succeeded, Is.True, string.Join("\n", result.Errors.Select(error => error.Description)));
        return user;
    }

    protected async Task<ChatEntity> AddChat(UserEntity owner, string type, params UserEntity[] participants)
    {
        var chat = new ChatEntity { Id = Guid.NewGuid(), OwnerId = owner.Id, Type = type, Name = "Общий" };
        Db.Chats.Add(chat);
        Db.ChatParticipants.AddRange(participants.Prepend(owner).DistinctBy(user => user.Id).Select(user =>
            new ChatParticipantEntity
            {
                ChatId = chat.Id, UserId = user.Id, Role = user.Id == owner.Id ? "owner" : "member",
            }));
        await Db.SaveChangesAsync();
        return chat;
    }

    protected MessengerController Chats(Guid userId) => As(new MessengerController(
        Db, Access, Users, Messenger, host, Configuration, NullLogger<MessengerController>.Instance), userId);

    protected SpacesController Spaces(Guid userId) => As(new SpacesController(Db, Access, Messenger), userId);

    protected AuthController Auth() => Auth(Services);

    protected AuthController Auth(IServiceProvider provider)
    {
        var db = provider.GetRequiredService<ChatDbContext>();
        var users = provider.GetRequiredService<UserManager<UserEntity>>();
        return As(new AuthController(users, provider.GetRequiredService<SignInManager<UserEntity>>(),
            new JwtTokenService(Configuration, users, db, Hub), new AccessService(db, Configuration),
            new EphemeralDataProtectionProvider(), Configuration, host, db), null);
    }

    protected AsyncServiceScope NewScope() => services.CreateAsyncScope();

    protected AvatarsController Avatars(Guid userId) => As(new AvatarsController(Db, Access, Hub), userId);

    protected static T As<T>(T controller, Guid? userId, Guid? sessionId = null) where T : ControllerBase
    {
        var http = new DefaultHttpContext();
        if (userId is Guid id)
            http.User = Principal(id, sessionId);
        controller.ControllerContext = new ControllerContext { HttpContext = http };
        return controller;
    }

    protected static ClaimsPrincipal Principal(Guid userId, Guid? sessionId = null)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, userId.ToString()) };
        if (sessionId is Guid session)
            claims.Add(new Claim("sid", session.ToString()));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    protected static void Fails(int status, AsyncTestDelegate action) =>
        Assert.That(Assert.ThrowsAsync<ApiException>(action)!.Status, Is.EqualTo(status));

    protected static Guid CreatedId(object result) => JsonSerializer.SerializeToElement(result).GetProperty("id").GetGuid();

    private sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("qsock-tests-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
