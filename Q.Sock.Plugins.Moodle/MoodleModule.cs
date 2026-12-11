using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models.Modules;

namespace Q.Sock.Server.Modules.Moodle;

public sealed partial class MoodleModule : ServerModule
{
    private const string LaunchPath = "/api/modules/moodle/web/launch";
    private const string DeviceCookie = "qsock-moodle-device";

    public override ModuleManifest Manifest { get; } = new("moodle", "Moodle", 1, CourseScreens());

    private static ModuleScreen[] CourseScreens()
    {
        var screens = new List<ModuleScreen>();
        AddCourseScreens(screens);
        return [.. screens];
    }

    static partial void AddCourseScreens(List<ModuleScreen> screens);

    public override bool IsConfigured(IConfiguration configuration) =>
        MoodleValidation.ValidSite(configuration["SiteId"]) &&
        Encoding.UTF8.GetByteCount(configuration["SharedSecret"] ?? "") >= 32;

    public override void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        var secret = Encoding.UTF8.GetBytes(configuration["SharedSecret"]!);
        services.AddSingleton(new MoodleOptions(configuration["SiteId"]!, secret));
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<MoodleDbContext>((provider, options) => options.UseSqlite(
            provider.GetRequiredService<ChatDbContext>().Database.GetDbConnection(),
            sqlite => sqlite.MigrationsHistoryTable(MoodleDbContext.MigrationsHistory)));
        services.AddScoped<MoodleRequests>();
        services.AddScoped<MoodleCourseSync>();
        services.AddScoped<MoodleLaunchService>();
        AddCourseFeatures(services, configuration);
    }

    static partial void AddCourseFeatures(IServiceCollection services, IConfiguration configuration);

    public override Task InitializeAsync(IServiceProvider services, CancellationToken token) =>
        services.GetRequiredService<MoodleDbContext>().MigrateAsync(token);

    public override void MapEndpoints(RouteGroupBuilder routes)
    {
        routes.MapPost("/sync", async (HttpRequest request, MoodleRequests signed, MoodleCourseSync sync) =>
        {
            var token = request.HttpContext.RequestAborted;
            await sync.Sync(await signed.Read<MoodleSync>(request, token), token);
            return Results.NoContent();
        }).AllowAnonymous();

        routes.MapPost("/launch", async (HttpRequest request, MoodleRequests signed, MoodleLaunchService launches) =>
        {
            var token = request.HttpContext.RequestAborted;
            var code = await launches.Issue(await signed.Read<MoodleLaunch>(request, token), token);
            request.HttpContext.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { url = $"{LaunchPath}?code={code}" });
        }).AllowAnonymous();

        routes.MapGet("/web/launch", Redeem).AllowAnonymous();
        MapCourseFeatures(routes);
    }

    static partial void MapCourseFeatures(RouteGroupBuilder routes);

    private static async Task<IResult> Redeem(HttpContext context, MoodleLaunchService launches, JwtTokenService tokens,
        IDataProtectionProvider protection, IConfiguration configuration, IWebHostEnvironment environment)
    {
        context.Response.Headers.CacheControl = "no-store";
        var (user, roomId) = await launches.Redeem(context.Request.Query["code"], context.RequestAborted);
        if (!context.Request.Cookies.TryGetValue(DeviceCookie, out var deviceId) ||
            !Guid.TryParseExact(deviceId, "N", out _))
        {
            deviceId = Guid.NewGuid().ToString("N");
            context.Response.Cookies.Append(DeviceCookie, deviceId, new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps || !environment.IsDevelopment(),
                SameSite = SameSiteMode.Lax,
                Path = LaunchPath,
                MaxAge = TimeSpan.FromDays(365),
            });
        }
        var session = await tokens.CreateSessionAsync(user, deviceId, "Веб-браузер · Moodle");
        BrowserSessionCookie.Write(context, protection, configuration, environment, session, rememberMe: false);
        return Results.LocalRedirect($"/chats?id={roomId:D}");
    }
}
