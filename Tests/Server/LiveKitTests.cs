using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;
using Q.Sock.Server.Controllers;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

[TestFixture]
[Category("Unit")]
internal sealed class LiveKitTests
{
    [Test]
    public async Task MediaTokenIsBoundToUserSessionShortLivedAndRestricted()
    {
        await using var fixture = new ServerFixture();
        await fixture.Initialize();
        var db = fixture.Get<ChatDbContext>();
        var calls = fixture.Get<CallService>();
        var owner = await fixture.AddUser("media-owner");
        var guest = await fixture.AddUser("media-guest");
        var chat = await fixture.AddChat(owner, guest);
        var call = await calls.Start(owner.Id, new() { ChatId = chat });
        var session = Guid.NewGuid();
        var controller = new CallsController(
            db,
            calls,
            fixture.Get<IConfiguration>(),
            fixture.Get<CallPresence>(),
            fixture.Get<LiveKitService>()
        )
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(
                        new ClaimsIdentity(
                            [
                                new Claim(ClaimTypes.NameIdentifier, owner.Id.ToString()),
                                new Claim("sid", session.ToString()),
                            ],
                            "fixture"
                        )
                    ),
                },
            },
        };

        await ApiAssert.Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));

        await calls.Join(call.Id, owner.Id, "media-connection", session);
        var response = (OkObjectResult)await controller.MediaToken(call.Id, CancellationToken.None);
        using var data = JsonDocument.Parse(JsonSerializer.Serialize(response.Value));
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(data.RootElement.GetProperty("Token").GetString());

        Assert.That(jwt.Subject, Is.EqualTo($"{owner.Id:N}:{session:N}"),
            "Токен привязан к пользователю и сеансу.");
        Assert.That(jwt.ValidTo - jwt.ValidFrom, Is.LessThanOrEqualTo(TimeSpan.FromMinutes(2)),
            "Токен должен быть короткоживущим.");

        await calls.Leave("media-connection", allowReconnect: true);
        await ApiAssert.Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));

        await calls.Join(call.Id, owner.Id, "media-connection", session);
        Assert.That(await controller.MediaToken(call.Id, CancellationToken.None), Is.TypeOf<OkObjectResult>(),
            "После переподключения тот же сеанс снова может получить медиатокен.");

        var member = await db.CallParticipants.FindAsync(call.Id, owner.Id);
        member!.Muted = true;
        member.CanShare = false;
        await db.SaveChangesAsync();
        response = (OkObjectResult)await controller.MediaToken(call.Id, CancellationToken.None);
        using var restricted = JsonDocument.Parse(JsonSerializer.Serialize(response.Value));
        var restrictedJwt = new JwtSecurityTokenHandler().ReadJwtToken(
            restricted.RootElement.GetProperty("Token").GetString()
        );
        using var payload = JsonDocument.Parse(restrictedJwt.Payload.SerializeToJson());
        var grants = payload.RootElement.GetProperty("video");
        var sources = grants.GetProperty("canPublishSources").EnumerateArray()
            .Select(value => value.GetString()).ToArray();

        Assert.That(grants.GetProperty("roomJoin").GetBoolean(), Is.True,
            "Ограниченный участник может подключиться.");
        Assert.That(sources, Is.EqualTo(new[] { "camera" }),
            "Ограниченный участник не может публиковать микрофон и экран.");

        member.Removed = true;
        await db.SaveChangesAsync();
        await ApiAssert.Status(403, () => controller.MediaToken(call.Id, CancellationToken.None));

        await calls.Leave("media-connection");
    }
}
