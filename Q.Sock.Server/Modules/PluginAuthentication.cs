using Microsoft.AspNetCore.DataProtection;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Modules;

internal sealed class PluginAuthentication(
    AccessService access, JwtTokenService tokens, IDataProtectionProvider protection,
    IConfiguration configuration, IWebHostEnvironment environment) : IPluginAuthentication<HttpContext>
{
    public async Task CreateBrowserSessionAsync(HttpContext context, Guid userId, string deviceId, string deviceName)
    {
        var user = await access.User(userId);
        var session = await tokens.CreateSessionAsync(user, deviceId, deviceName);
        BrowserSessionCookie.Write(context, protection, configuration, environment, session, rememberMe: false);
    }
}
