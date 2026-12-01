using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/notifications/android-push")]
public sealed class AndroidPushController(AndroidPushService service) : ControllerBase
{
    [HttpGet]
    public object Get() => new { projectId = service.ProjectId };

    [HttpPut, EnableRateLimiting("auth"), RequestSizeLimit(48 * 1024)]
    public IActionResult Subscribe(AndroidPushSettings settings)
    {
        if (service.ProjectId is null)
            return Conflict(new { message = "На сервере не настроен FCM." });
        if (!AndroidPushService.Validate(settings))
            return BadRequest(new { message = "Недопустимая подписка Android." });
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
