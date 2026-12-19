using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Extensions;
using Q.Sock.Server.Services;
using Q.Sock.Server.Modules;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true);
if (builder.Configuration["InstanceConfiguration"] is { Length: > 0 } instanceConfiguration)
    builder.Configuration.AddJsonFile(Path.GetFullPath(instanceConfiguration), optional: false);
builder.Configuration.AddEnvironmentVariables().AddCommandLine(args);

var stateDirectory = builder.Configuration["State:Directory"] ?? Path.Combine(builder.Environment.ContentRootPath, "state");
Directory.CreateDirectory(stateDirectory);
var s3ConfigPath=Path.Combine(stateDirectory,"storage-s3.json");
if(File.Exists(s3ConfigPath)) builder.Configuration.AddJsonFile(Path.GetFullPath(s3ConfigPath),false,false);
var pluginSettings = new PluginSettingsStore(stateDirectory, builder.Configuration);
builder.Configuration.AddInMemoryCollection(pluginSettings.StartupOverrides());
builder.Services.AddSingleton(pluginSettings);
builder.Services.AddSingleton(new PluginRegistry());
builder
    .Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(stateDirectory, "keys")));
var configuredKey = builder.Configuration["Jwt:Key"];
if (
    string.IsNullOrWhiteSpace(configuredKey)
    || configuredKey.StartsWith("development-only", StringComparison.Ordinal)
)
{
    var keyPath = Path.Combine(stateDirectory, "jwt.key");
    if (!File.Exists(keyPath))
        File.WriteAllText(keyPath, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
    builder.Configuration["Jwt:Key"] = File.ReadAllText(keyPath).Trim();
}

builder.Services.AddRazorPages(options =>
{
    options.Conventions.AddPageRoute("/Auth", "");
    options.Conventions.AddPageRoute("/Auth", "login");
    options.Conventions.AddPageRoute("/Auth", "register");
    options.Conventions.AddPageRoute("/Auth", "profile");
    options.Conventions.AddPageRoute("/Chats", "admin");
});
builder.Services.AddSharedResourceVersioning();
builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddSignalR(options => options.AddFilter<ActiveSessionHubFilter>());
builder.Services.AddScoped<AccessService>();
builder.Services.AddSingleton<S3AttachmentStorage>();
builder.Services.AddHostedService<SqliteBackupWorker>();
builder.Services.AddScoped<MessengerService>();
builder.Services.AddScoped<CallService>();
builder.Services.AddSingleton<CallPresence>();
builder.Services.AddSingleton<UserPresence>();
if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["LiveKit:Url"]))
{
    builder.Configuration["LiveKit:DevelopmentExecutable"] ??= Path.Combine(builder.Environment.ContentRootPath, "state", "tools", "livekit-server.exe");
    builder.Configuration.AddInMemoryCollection();
    builder.Services.AddHostedService<DevelopmentMediaServer>();
}
builder.Services.AddHostedService<CallPolicyReconciler>();
builder.Services.AddHttpClient<LiveKitService>(client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddRateLimiter(options =>
    options.AddPolicy(
        "auth",
        context =>
            RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new() { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }
            )
    )
);
builder.Services.AddDbContextFactory<ChatDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("ChatDatabase")
        ?? new SqliteConnectionStringBuilder { DataSource = Path.Combine(stateDirectory, "chat.db") }.ToString())
);
builder
    .Services.AddIdentityCore<UserEntity>(options =>
    {
        options.User.RequireUniqueEmail = false;
        options.User.AllowedUserNameCharacters = string.Empty;
        options.Password.RequiredLength = AuthValidation.Registration.Password.MinimumLength
            ?? throw new InvalidOperationException("В DTO регистрации не задан минимальный размер пароля.");
        options.Password.RequireDigit = false;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireLowercase = false;
    })
    .AddErrorDescriber<AuthIdentityErrorDescriber>()
    .AddUserValidator<UserNameValidator>()
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<ChatDbContext>()
    .AddSignInManager();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<IPluginDatabase, PluginDatabase>();
builder.Services.AddScoped<IPluginFiles, PluginFiles>();
builder.Services.AddScoped<IPluginAccess>(services => services.GetRequiredService<AccessService>());
builder.Services.AddScoped<IPluginMessenger>(services => services.GetRequiredService<MessengerService>());
builder.Services.AddScoped<IPluginCalls>(services => services.GetRequiredService<CallService>());
builder.Services.AddScoped<IPluginAuthentication<HttpContext>, PluginAuthentication>();

var jwt = builder.Configuration.GetSection("Jwt");
builder
    .Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt["Issuer"],
            ValidateAudience = true,
            ValidAudience = jwt["Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Key"]!)),
            ValidateLifetime = true,
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var sessionIdClaim = context.Principal?.FindFirstValue("sid");
                if (!Guid.TryParse(sessionIdClaim, out var sessionId))
                {
                    context.Fail("Token does not identify a session.");
                    return;
                }

                var factory = context.HttpContext.RequestServices.GetRequiredService<
                    IDbContextFactory<ChatDbContext>
                >();
                await using var db = await factory.CreateDbContextAsync();
                var uid = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var active =
                    Guid.TryParse(uid, out var userId)
                    && await db.Users.AnyAsync(u => u.Id == userId && !u.IsSuspended)
                    && await db.DeviceSessions.AnyAsync(session =>
                        session.Id == sessionId
                        && session.RevokedAtUtc == null
                        && session.UserId == userId
                        && session.ExpiresAtUtc > DateTime.UtcNow
                    );
                if (!active)
                    context.Fail("Session is no longer active.");
            },
            OnMessageReceived = context =>
            {
                var http = context.HttpContext;
                if (HttpMethods.IsGet(http.Request.Method) && !http.Request.Headers.ContainsKey("Authorization")
                    && http.GetEndpoint()?.Metadata.GetMetadata<Q.Sock.Shared.Plugins.PluginMediaEndpoint>() != null
                    && http.Request.Cookies.TryGetValue("qs-media", out var ticket))
                {
                    var protector = http.RequestServices.GetRequiredService<IDataProtectionProvider>()
                        .CreateProtector("qs.media.v1", http.Request.Path.Value!).ToTimeLimitedDataProtector();
                    try { context.Token = protector.Unprotect(ticket); }
                    catch (CryptographicException) { context.Fail("Playback expired."); }
                    return Task.CompletedTask;
                }
                var token = context.Request.Query["access_token"];
                if (
                    !string.IsNullOrEmpty(token)
                    && context.HttpContext.Request.Path.StartsWithSegments("/chat")
                )
                    context.Token = token;
                return Task.CompletedTask;
            },
        };
    });
builder.Services.AddAuthorization(options => options.AddPolicy("qsock-plugin-admin", policy => policy.RequireAuthenticatedUser().RequireAssertion(async context =>
{
    if (context.Resource is not HttpContext http) return false;
    var db = http.RequestServices.GetRequiredService<ChatDbContext>();
    return Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
        && await db.Users.AnyAsync(u => u.Id == id && u.Role == Q.Sock.Shared.Models.UserRole.Admin && !u.IsSuspended);
})));
builder.AddServerModule<ServerInfoModule>();
builder.LoadServerModules();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.Use(
    async (context, next) =>
    {
        try
        {
            await next();
        }
        catch (ApiException e)
        {
            context.Response.StatusCode = e.Status;
            await context.Response.WriteAsJsonAsync(new { error = e.Message });
        }
    }
);
app.Use(
    async (context, next) =>
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        await next();
    }
);
app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<ChatDbContext>();
    await dbContext.Database.MigrateAsync();
    await DatabaseBootstrap.Initialize(scope.ServiceProvider);
}

await app.InitializeServerModulesAsync();
app.MapControllers();
app.MapServerModules();
app.MapHub<ChatHub>("/chat");
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapGet("/api/server", async (AccessService access) =>
    new Q.Sock.Shared.Models.ServerInfo { Policy = await access.Policy() });

// Shared Resources
app.AddSharedResource(
    "/resources/material-icons.json",
    "MaterialIcons/material-icons.json",
    "application/json");

app.AddSharedResource(
    "/resources/logo.svg",
    "logo.svg",
    "image/svg+xml");

app.AddSharedResource(
    "/resources/notification-icon.png",
    "notification-icon.png",
    "image/png");

foreach (var sound in new[] { "message", "call_in", "call_out", "ring" })
    app.AddSharedResource($"/resources/audio/{sound}.wav", $"Audio/{sound}.wav", "audio/wav");

app.AddSharedResource(
    "/resources/themes/dark.json",
    "Themes/dark.json",
    "application/json");

app.AddSharedResource(
    "/resources/themes/light.json",
    "Themes/light.json",
    "application/json");

app.AddSharedResource(
    "/resources/themes/midnight.json",
    "Themes/midnight.json",
    "application/json");

app.AddSharedResource(
    "/resources/fonts/inter.ttf",
    "Fonts/Inter/InterVariable.ttf",
    "font/ttf");

app.AddSharedResource(
    "/resources/fonts/inter-italic.ttf",
    "Fonts/Inter/InterVariable-Italic.ttf",
    "font/ttf");

app.Run();
