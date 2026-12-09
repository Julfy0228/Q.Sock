using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Plugins.Moodle;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

/// <summary>
/// Изолированный стенд на SQLite в памяти. Параметр configureMedia включает LiveKit
/// (режим SFU), его отсутствие эмулирует P2P-конфигурацию. Настройки пароля
/// совпадают с продакшн-конфигурацией Q.Sock.Server.
/// </summary>
internal sealed class ServerFixture : IAsyncDisposable
{
    public const string MoodleSecret = "local-fixture-moodle-secret-more-than-32-characters";

    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly ServiceProvider provider;
    private readonly AsyncServiceScope scope;

    public ServerFixture()
        : this(configureMedia: true) { }

    public ServerFixture(bool configureMedia)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Jwt:Key"] = "local-fixture-jwt-key-more-than-32-characters",
            ["Jwt:Issuer"] = "qsock-tests",
            ["Jwt:Audience"] = "qsock-tests",
            ["Moodle:Connections:0:Id"] = "fixture",
            ["Moodle:Connections:0:Secret"] = MoodleSecret,
        };
        if (configureMedia)
        {
            settings["LiveKit:Url"] = "https://media.example.test";
            settings["LiveKit:ApiKey"] = "fixture-key";
            settings["LiveKit:ApiSecret"] = "fixture-livekit-secret-with-at-least-32-bytes";
        }
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddLogging();
        services.AddHttpClient();
        services.AddHttpClient<LiveKitService>();
        services.AddSignalR();
        services.AddDbContext<ChatDbContext>(options => options.UseSqlite(connection));
        services.AddDbContext<MoodleDbContext>(options => options.UseSqlite(connection));
        services
            .AddIdentityCore<UserEntity>(options =>
            {
                // Совпадает с продакшн-конфигурацией Q.Sock.Server/Program.cs.
                options.User.RequireUniqueEmail = false;
                options.User.AllowedUserNameCharacters =
                    "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._-";
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireLowercase = false;
            })
            .AddEntityFrameworkStores<ChatDbContext>();
        services.AddScoped<AccessService>();
        services.AddScoped<MessengerService>();
        services.AddScoped<CallService>();
        services.AddSingleton<CallPresence>();
        services.AddScoped<JwtTokenService>();
        services.AddScoped<MoodleService>();
        provider = services.BuildServiceProvider();
        scope = provider.CreateAsyncScope();
    }

    public async Task Initialize()
    {
        await connection.OpenAsync();
        await Get<ChatDbContext>().Database.EnsureCreatedAsync();
        await Get<MoodleDbContext>().GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
    }

    public T Get<T>() where T : notnull => scope.ServiceProvider.GetRequiredService<T>();

    public async Task<UserEntity> AddUser(string name)
    {
        var user = new UserEntity { Id = Guid.NewGuid(), UserName = name };
        var result = await Get<UserManager<UserEntity>>().CreateAsync(user);
        if (!result.Succeeded)
            throw new InvalidOperationException(
                string.Join(", ", result.Errors.Select(error => error.Description))
            );
        return user;
    }

    public async Task<Guid> AddChat(UserEntity owner, UserEntity member)
    {
        var db = Get<ChatDbContext>();
        var id = Guid.NewGuid();
        db.Chats.Add(new() { Id = id, OwnerId = owner.Id, Name = "Fixture discussion" });
        db.ChatParticipants.AddRange(
            new() { ChatId = id, UserId = owner.Id, Role = "owner" },
            new() { ChatId = id, UserId = member.Id }
        );
        await db.SaveChangesAsync();
        return id;
    }

    public async ValueTask DisposeAsync()
    {
        await scope.DisposeAsync();
        await provider.DisposeAsync();
        await connection.DisposeAsync();
    }
}
