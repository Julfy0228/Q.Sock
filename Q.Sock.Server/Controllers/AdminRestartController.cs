using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/restart")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminRestartController(ChatDbContext db, AccessService access, IHostApplicationLifetime lifetime) : ControllerBase
{
    private static readonly Guid Instance = Guid.NewGuid();

    // Only the managed Linux unit promises to start a new process after exit 75.
    private static bool Supported => OperatingSystem.IsLinux()
        && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("INVOCATION_ID"))
        && System.IO.File.Exists("/proc/self/cgroup")
        && System.IO.File.ReadLines("/proc/self/cgroup").Any(x => x.EndsWith("/qsock.service", StringComparison.Ordinal))
        && System.IO.File.Exists("/etc/systemd/system/qsock.service")
        && System.IO.File.ReadLines("/etc/systemd/system/qsock.service").Contains("Restart=on-failure");

    [HttpGet]
    public async Task<object> Status()
    {
        await access.Admin(User.UserId());
        return new { instance = Instance, supported = Supported };
    }

    [HttpPost]
    public async Task<IActionResult> Restart([FromBody] RestartRequest input)
    {
        var user = User.UserId();
        await access.Admin(user);
        if (!Supported) throw new ApiException(409, "Нужна служба qsock.service с автоперезапуском.");
        if (input.Instance != Instance) throw new ApiException(409, "Сервер уже перезапущен. Обновите страницу.");
        access.Audit(user, "server.restart", new { });
        await db.SaveChangesAsync();
        Response.OnCompleted(() =>
        {
            Environment.ExitCode = 75;
            lifetime.StopApplication();
            return Task.CompletedTask;
        });
        return Accepted(new { instance = Instance });
    }

    public sealed record RestartRequest(Guid Instance);
}
