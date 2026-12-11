using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Services;

internal static class BrowserSessionCookie
{
    private const string Name = "qsock-browser-session";

    internal sealed record Session(Guid SessionId, string RefreshToken, bool RememberMe);

    internal static Session? Read(HttpRequest request, IDataProtectionProvider protection)
    {
        if (!request.Cookies.TryGetValue(Name, out var value))
            return null;
        try { return JsonSerializer.Deserialize<Session>(Protector(protection).Unprotect(value)); }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    internal static void Write(HttpContext context, IDataProtectionProvider protection, IConfiguration configuration,
        IWebHostEnvironment environment, AuthResponse response, bool rememberMe)
    {
        var options = CookieOptions(context.Request, environment);
        if (rememberMe)
            options.MaxAge = TimeSpan.FromDays(configuration.GetValue("Jwt:RefreshTokenDays", 14));
        var session = new Session(response.SessionId, response.RefreshToken, rememberMe);
        context.Response.Cookies.Append(Name, Protector(protection).Protect(JsonSerializer.Serialize(session)), options);
        context.Response.Headers.CacheControl = "no-store";
    }

    internal static void Delete(HttpContext context, IWebHostEnvironment environment)
    {
        context.Response.Cookies.Delete(Name, CookieOptions(context.Request, environment));
        context.Response.Headers.CacheControl = "no-store";
    }

    private static IDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector("Q.Sock.BrowserSession.v1");

    private static CookieOptions CookieOptions(HttpRequest request, IWebHostEnvironment environment) => new()
    {
        HttpOnly = true,
        Secure = request.IsHttps || !environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth/web",
    };
}
