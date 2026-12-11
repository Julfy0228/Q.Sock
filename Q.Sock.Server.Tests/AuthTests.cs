using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Tests;

public sealed class AuthTests : ServerFixture
{
    private const string Password = "test password";

    [TestCase("julfy", "Имя 🐱", "abcdefgh", true)]
    [TestCase("JuLfY123", "Имя со спецсимволом &", "abcdefgh", true)]
    [TestCase("julfy_", "Имя", "abcdefgh", false)]
    [TestCase("julfy", "   ", "abcdefgh", false)]
    [TestCase("julfy", "Имя", "short", false)]
    public void RegistrationValidationUsesSharedAttributes(string login, string name, string password, bool valid)
    {
        var request = new RegisterRequest
        {
            UserName = login, Password = password, DisplayName = name,
            DeviceId = "device", DeviceName = "Browser",
        };
        Assert.That(Validator.TryValidateObject(request, new ValidationContext(request), [], true), Is.EqualTo(valid));
    }

    [Test]
    public async Task RegistrationNormalizesLoginAndWrongPasswordDoesNotCreateSession()
    {
        var auth = Auth();
        var result = await auth.Register(new RegisterRequest
        {
            UserName = "Alice", Password = Password, DisplayName = "Алиса 🐱", DeviceId = "Desktop", DeviceName = "Desktop",
        });
        Assert.That(result.Result, Is.TypeOf<OkObjectResult>());
        var user = await Db.Users.SingleAsync();
        Assert.That(user.UserName, Is.EqualTo("alice"));
        Assert.That(user.DisplayName, Is.EqualTo("Алиса 🐱"));

        var request = new LoginRequest { UserName = "ALICE", Password = "wrong", DeviceId = "Other", DeviceName = "Other" };
        Assert.That((await auth.Login(request)).Result, Is.TypeOf<UnauthorizedResult>());
        Assert.That(await Db.DeviceSessions.CountAsync(), Is.EqualTo(1));
        request.Password = Password;
        Assert.That((await auth.Login(request)).Result, Is.TypeOf<OkObjectResult>());
        Assert.That(await Db.DeviceSessions.CountAsync(), Is.EqualTo(2));
    }

    [Test]
    public async Task RegistrationOfflinePolicyCreatesNoUsers()
    {
        var admin = await AddUser("admin", admin: true);
        await Spaces(admin.Id).Policy(new ServerPolicy { AllowRegistration = false });
        var result = await Auth().Register(new RegisterRequest
        {
            UserName = "alice", Password = Password, DisplayName = "Alice", DeviceId = "pc", DeviceName = "PC",
        });
        Assert.That(((ObjectResult)result.Result!).StatusCode, Is.EqualTo(403));
        Assert.That(await Db.Users.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task RefreshRotatesTokenAndPersistedHashRejectsReplay()
    {
        var user = await AddUser("alice");
        var first = await Tokens.CreateSessionAsync(user, "device", "Browser");
        var request = new RefreshRequest { SessionId = first.SessionId, RefreshToken = first.RefreshToken };
        var refreshed = await Tokens.RefreshSessionAsync(request);
        Assert.That(refreshed, Is.Not.Null);
        Assert.That(refreshed!.RefreshToken, Is.Not.EqualTo(first.RefreshToken));
        Assert.That(await Tokens.RefreshSessionAsync(request), Is.Null);
        var saved = await Db.DeviceSessions.AsNoTracking().SingleAsync();
        Assert.That(saved.RefreshTokenHash, Is.EqualTo(JwtTokenService.HashRefreshToken(refreshed.RefreshToken)));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(refreshed.AccessToken);
        Assert.That(jwt.Claims.Single(claim => claim.Type == "sid").Value, Is.EqualTo(first.SessionId.ToString()));
    }

    [Test]
    public async Task SigningInOnSameDeviceReplacesItsTokenOnly()
    {
        var user = await AddUser("alice");
        var replaced = await Tokens.CreateSessionAsync(user, "a", "One");
        var retained = await Tokens.CreateSessionAsync(user, "b", "Two");
        var current = await Tokens.CreateSessionAsync(user, "a", "One");
        var active = await Db.DeviceSessions.AsNoTracking().Where(session => session.RevokedAtUtc == null)
            .Select(session => session.Id).ToArrayAsync();

        Assert.That(active, Is.EquivalentTo(new[] { retained.SessionId, current.SessionId }));
        Assert.That(await Tokens.RefreshSessionAsync(new RefreshRequest
            { SessionId = replaced.SessionId, RefreshToken = replaced.RefreshToken }), Is.Null);
    }

    [Test]
    public async Task RevokingOtherDevicesPreservesOwnDeviceAndOtherAccount()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob");
        var current = await Tokens.CreateSessionAsync(alice, "a", "Current");
        var other = await Tokens.CreateSessionAsync(alice, "b", "Other");
        var bobSession = await Tokens.CreateSessionAsync(bob, "b", "Bob");
        var sessions = As(new SessionsController(Factory, Hub), alice.Id, current.SessionId);

        var result = (OkObjectResult)(await sessions.GetSessions()).Result!;
        var listed = (IReadOnlyList<DeviceSessionResponse>)result.Value!;
        Assert.That(listed.Single(row => row.IsCurrent).Id, Is.EqualTo(current.SessionId));
        Assert.That(await sessions.RevokeSession(bobSession.SessionId), Is.TypeOf<NotFoundResult>());
        await sessions.RevokeOtherSessions();
        var saved = await Db.DeviceSessions.AsNoTracking().Where(session => session.RevokedAtUtc != null).SingleAsync();
        Assert.That(saved.Id, Is.EqualTo(other.SessionId));
    }

    [Test]
    public async Task BrowserSessionStoresRefreshTokenInHttpOnlyCookieAndLogoutRevokesIt()
    {
        const string header = "X-QSock-Browser-Session";
        var auth = Auth();
        auth.Request.Scheme = "https";
        auth.Request.Headers[header] = "persistent";
        var registration = await auth.Register(new RegisterRequest
        {
            UserName = "alice", Password = Password, DisplayName = "Alice", DeviceId = "test", DeviceName = "Browser",
        });
        var cookie = auth.Response.Headers.SetCookie.Single()!;
        Assert.That(cookie, Does.Contain("httponly").IgnoreCase.And.Contain("secure").IgnoreCase);
        Assert.That(cookie, Does.Contain("max-age=").IgnoreCase);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(((OkObjectResult)registration.Result!).Value);
        Assert.That(payload.TryGetProperty("RefreshToken", out _), Is.False);
        auth.Request.Headers.Cookie = cookie.Split(';')[0];
        Assert.That(await auth.LogoutBrowser(), Is.TypeOf<BadRequestResult>());
        auth.Request.Headers[header] = "session";
        Assert.That(await auth.LogoutBrowser(), Is.TypeOf<NoContentResult>());
        Assert.That((await Db.DeviceSessions.AsNoTracking().SingleAsync()).RevokedAtUtc, Is.Not.Null);
    }

    [Test]
    public async Task PrincipalAndAccessRejectMissingSuspendedOrNonMember()
    {
        var alice = await AddUser("alice");
        var bob = await AddUser("bob", suspended: true);
        var chat = await AddChat(alice, "group", bob);
        Assert.That(Principal(alice.Id).UserId(), Is.EqualTo(alice.Id));
        Assert.That(Assert.Throws<ApiException>(() => new System.Security.Claims.ClaimsPrincipal().UserId())!.Status, Is.EqualTo(401));
        Fails(403, () => Access.Chat(chat.Id, bob.Id));
        Fails(403, () => Access.User(Guid.NewGuid()));
        var participant = (await Db.ChatParticipants.FindAsync(chat.Id, alice.Id))!;
        participant.CanWrite = false;
        await Db.SaveChangesAsync();
        await Access.Chat(chat.Id, alice.Id);
        Fails(403, () => Access.Chat(chat.Id, alice.Id, write: true));
    }
}
