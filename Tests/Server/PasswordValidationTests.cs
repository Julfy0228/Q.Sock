using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Server;

/// <summary>
/// Проверка требований ТЗ к паролям: минимум 8 символов, остальные правила
/// (цифры, регистр, спецсимволы) продакшн-конфигурацией не обязательны.
/// </summary>
[TestFixture]
[Category("Security")]
internal sealed class PasswordValidationTests
{
    private static async Task<AuthController> CreateController(ServerFixture fixture)
    {
        var configuration = fixture.Get<IConfiguration>();
        return new AuthController(
            fixture.Get<UserManager<UserEntity>>(),
            null!,
            fixture.Get<JwtTokenService>(),
            fixture.Get<AccessService>(),
            new ExternalAuthentication([], configuration)
        );
    }

    [Test]
    public async Task SevenCharacterPasswordIsRejected()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var controller = await CreateController(fixture);

        var result = await controller.Register(
            new RegisterRequest
            {
                UserName = "short-password-user",
                Password = "1234567",
                DeviceId = Guid.NewGuid().ToString(),
                DeviceName = "Password validation test",
            }
        );

        Assert.That(result.Result, Is.InstanceOf<ObjectResult>(),
            "Пароль из 7 символов должен отклоняться сервером.");
        var problem = (ObjectResult)result.Result!;
        Assert.That(problem.StatusCode, Is.EqualTo(400),
            "Пароль из 7 символов должен отклоняться сервером.");
        var serialized = System.Text.Json.JsonSerializer.Serialize(problem.Value);
        Assert.That(serialized, Does.Contain("PasswordTooShort").Or.Contain("не менее 8"),
            "Причина отклонения должна быть указана явно.");
    }

    [Test]
    public async Task EightCharacterPasswordIsAccepted()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var controller = await CreateController(fixture);

        var result = await controller.Register(
            new RegisterRequest
            {
                UserName = "valid-password-user",
                Password = "12345678",
                DeviceId = Guid.NewGuid().ToString(),
                DeviceName = "Password validation test",
            }
        );

        Assert.That(result.Result, Is.InstanceOf<Microsoft.AspNetCore.Mvc.OkObjectResult>(),
            "Допустимый пароль из 8 символов должен приниматься.");
        var response = (Q.Sock.Shared.Models.Auth.AuthResponse)
            ((Microsoft.AspNetCore.Mvc.OkObjectResult)result.Result!).Value!;
        Assert.That(response.AccessToken, Is.Not.Empty, "Регистрация должна открыть сеанс.");
    }
}
