using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/notifications/browser-push")]
public sealed class BrowserPushController(BrowserPushService service) : ControllerBase
{
    [HttpGet]
    public object Get() => new { publicKey = service.PublicKey, subscribed = service.IsSubscribed(SessionId) };

    [HttpPut, EnableRateLimiting("auth"), RequestSizeLimit(48 * 1024)]
    public IActionResult Subscribe(BrowserPushSettings settings)
    {
        if (service.PublicKey is null)
            return Conflict(new { message = "На сервере не настроен Web Push." });
        if (!BrowserPushService.Validate(settings))
            return BadRequest(new { message = "Недопустимая подписка браузера." });
        service.Subscribe(SessionId, User.UserId(), settings);
        return NoContent();
    }

    [HttpDelete]
    public IActionResult Unsubscribe()
    {
        service.Unsubscribe(SessionId);
        return NoContent();
    }

    private Guid SessionId => Guid.Parse(User.FindFirstValue("sid")!);
}
