using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
public sealed partial class AuthController(
    UserManager<UserEntity> userManager,
    SignInManager<UserEntity> signInManager,
    JwtTokenService tokenService,
    AccessService access,
    IDataProtectionProvider protection,
    IConfiguration configuration,
    IWebHostEnvironment environment,
    ChatDbContext db
) : ControllerBase
{
    [HttpPost("register")]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request)
    {
        var user = new UserEntity
        {
            Id = Guid.NewGuid(),
            UserName = request.UserName.ToLowerInvariant(),
            DisplayName = request.DisplayName,
        };

        // Identity uses the same scoped context; the invitation and account commit together.
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var mode = (await access.Policy()).RegistrationMode;
            if (mode == RegistrationMode.InviteOnly)
            {
                var code = request.InviteCode?.Trim();
                if (code is null || code.Length != 48 || !code.All(Uri.IsHexDigit))
                    return StatusCode(403, new { error = "Требуется действительное приглашение." });
                var hash = AdminInvitesController.Hash(code);
                var now = DateTime.UtcNow;
                var updated = await db.RegistrationInvites.Where(invite =>
                    invite.CodeHash == hash && invite.RevokedAtUtc == null &&
                    invite.ExpiresAtUtc > now && invite.UsedCount < invite.MaxUses)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(invite => invite.UsedCount,
                        invite => invite.UsedCount + 1));
                if (updated != 1)
                    return StatusCode(403, new { error = "Требуется действительное приглашение." });
                user.RegistrationInviteId = await db.RegistrationInvites.Where(invite => invite.CodeHash == hash)
                    .Select(invite => invite.Id).SingleAsync();
            }
            else if (mode != RegistrationMode.Open)
                return StatusCode(403, new { error = "Регистрация отключена администратором." });

            var result = await userManager.CreateAsync(user, request.Password);
            if (!result.Succeeded)
            {
                return RegistrationProblem(result.Errors
                    .GroupBy(error => error.Code)
                    .ToDictionary(
                        group => group.Key,
                        group => group.Select(error => error.Description).Distinct().ToArray()
                    ));
            }
            await transaction.CommitAsync();
        }

        return SessionResult(await tokenService.CreateSessionAsync(user, request.DeviceId, request.DeviceName));
    }

    [HttpPost("login")]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
    {
        var user = await userManager.FindByNameAsync(request.UserName.Trim());
        if (user is null || user.IsSuspended)
            return Unauthorized();

        var signInResult = await signInManager.CheckPasswordSignInAsync(
            user,
            request.Password,
            lockoutOnFailure: true
        );
        if (!signInResult.Succeeded)
            return Unauthorized();

        return SessionResult(await tokenService.CreateSessionAsync(user, request.DeviceId, request.DeviceName));
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<AuthResponse>> Refresh(RefreshRequest request)
    {
        var response = await tokenService.RefreshSessionAsync(request);
        return response is null ? Unauthorized() : Ok(response);
    }

    private ActionResult RegistrationProblem(Dictionary<string, string[]> errors)
    {
        var problem = new ValidationProblemDetails(errors);
        problem.Extensions["error"] = string.Join("\n", errors.Values.SelectMany(messages => messages));
        return ValidationProblem(problem);
    }

}
