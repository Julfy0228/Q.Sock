using Microsoft.EntityFrameworkCore;
using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class SessionTests
{
    [Test]
    public async Task DeviceSessionsStoreHashesAndRotateRefreshTokens()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var db = fixture.Get<ChatDbContext>();
        var tokens = fixture.Get<JwtTokenService>();
        var user = await fixture.AddUser("account");

        var first = await tokens.CreateSessionAsync(user, "device-1", "Desktop");
        var second = await tokens.CreateSessionAsync(user, "device-2", "Android");

        var saved = await db.DeviceSessions.AsNoTracking().SingleAsync(session => session.Id == first.SessionId);
        Assert.That(saved.RefreshTokenHash, Is.EqualTo(JwtTokenService.HashRefreshToken(first.RefreshToken)),
            "В БД должен храниться хеш, а не токен.");
        Assert.That(saved.RefreshTokenHash, Is.Not.EqualTo(first.RefreshToken),
            "В БД должен храниться хеш, а не токен.");

        var rotated = await tokens.RefreshSessionAsync(
            new() { SessionId = first.SessionId, RefreshToken = first.RefreshToken }
        );
        Assert.That(rotated, Is.Not.Null, "Обновление должно возвращать новую сессию.");
        Assert.That(rotated!.SessionId, Is.EqualTo(first.SessionId), "Обновление сохраняет ID устройства.");
        Assert.That(rotated.RefreshToken, Is.Not.EqualTo(first.RefreshToken),
            "Обновление меняет токен.");

        Assert.That(
            await tokens.RefreshSessionAsync(new() { SessionId = first.SessionId, RefreshToken = first.RefreshToken }),
            Is.Null,
            "Старый токен нельзя использовать повторно."
        );
        Assert.That(
            await tokens.RefreshSessionAsync(new() { SessionId = second.SessionId, RefreshToken = rotated.RefreshToken }),
            Is.Null,
            "Новый токен нельзя использовать для другой сессии."
        );

        var signedInAgain = await tokens.CreateSessionAsync(user, "device-1", "Desktop");
        var active = await db.DeviceSessions.AsNoTracking()
            .Where(session => session.RevokedAtUtc == null)
            .Select(session => session.Id)
            .ToArrayAsync();
        Assert.That(active.ToHashSet().SetEquals([second.SessionId, signedInAgain.SessionId]),
            "Повторный вход должен оставить только новый сеанс устройства."
        );
        Assert.That(
            await tokens.RefreshSessionAsync(new() { SessionId = first.SessionId, RefreshToken = rotated.RefreshToken }),
            Is.Null,
            "Заменённый при повторном входе сеанс нельзя обновить."
        );
    }
}
