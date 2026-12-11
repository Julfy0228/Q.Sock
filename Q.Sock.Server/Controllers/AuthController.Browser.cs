using Microsoft.AspNetCore.Mvc;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Controllers;

public sealed partial class AuthController
{
    private const string BrowserHeader = "X-QSock-Browser-Session";

    [HttpPost("web/refresh")]
    public async Task<IActionResult> RefreshBrowser()
    {
        if (!HasBrowserHeader())
            return BadRequest();

        var browser = BrowserSessionCookie.Read(Request, protection);
        if (browser is null)
            return Unauthorized();

        var response = await tokenService.RefreshSessionAsync(new RefreshRequest
        {
            SessionId = browser.SessionId,
            RefreshToken = browser.RefreshToken,
        });
        return response is null ? Unauthorized() : WriteBrowserSession(response, browser.RememberMe);
    }

    [HttpPost("web/logout")]
    public async Task<IActionResult> LogoutBrowser()
    {
        if (!HasBrowserHeader())
            return BadRequest();

        if (BrowserSessionCookie.Read(Request, protection) is { } browser)
            await tokenService.RevokeBrowserSessionAsync(browser.SessionId);

        BrowserSessionCookie.Delete(HttpContext, environment);
        return NoContent();
    }

    private OkObjectResult SessionResult(AuthResponse response) => Request.Headers[BrowserHeader].ToString() switch
    {
        "persistent" => WriteBrowserSession(response, rememberMe: true),
        "session" => WriteBrowserSession(response, rememberMe: false),
        _ => Ok(response),
    };

    private bool HasBrowserHeader() => Request.Headers[BrowserHeader].ToString() == "session";

    private OkObjectResult WriteBrowserSession(AuthResponse response, bool rememberMe)
    {
        BrowserSessionCookie.Write(HttpContext, protection, configuration, environment, response, rememberMe);
        return Ok(new { response.AccessToken, response.SessionId, response.ExpiresAtUtc });
    }
}
