using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Q.Sock.Server.Controllers;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Tests;

public sealed class RegistrationInvitesTests : ServerFixture
{
    protected override bool UseFileDatabase => true;

    [Test]
    public async Task ConcurrentRegistrationCannotExceedOneUse()
    {
        var admin = await AddUser("admin", admin:true);
        await Spaces(admin.Id).Policy(new ServerPolicy { RegistrationMode = RegistrationMode.InviteOnly });
        var (id,code) = await Create(admin.Id);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 0;
        Task<int> Attempt(string login) => Task.Run(async () =>
        {
            await using var scope = NewScope();
            var auth = Auth(scope.ServiceProvider);
            if (Interlocked.Increment(ref waiting) == 2) ready.TrySetResult();
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var response = await auth.Register(Request(login,code));
            return ((ObjectResult)response.Result!).StatusCode ?? 200;
        });
        var results = await Task.WhenAll(Attempt("alice"),Attempt("bob"));
        Assert.That(results, Is.EquivalentTo(new[]{200,403}));
        Assert.That(await Db.RegistrationInvites.Where(x => x.Id == id).Select(x => x.UsedCount).SingleAsync(), Is.EqualTo(1));
        Assert.That(await Db.Users.CountAsync(), Is.EqualTo(2));
        Assert.That(await Db.DeviceSessions.CountAsync(), Is.EqualTo(1));
    }

    private AdminInvitesController Invites(Guid id) => As(new AdminInvitesController(Db, Access), id);

    private static RegisterRequest Request(string login, string? code = null) => new()
    {
        UserName = login, DisplayName = login, Password = "test password",
        DeviceId = "test", DeviceName = "Browser", InviteCode = code
    };

    private async Task<(Guid Id, string Code)> Create(Guid admin, int uses = 1)
    {
        var result = JsonSerializer.SerializeToElement(await Invites(admin).Create(new("Test", uses, 24)));
        return (result.GetProperty("invite").GetProperty("Id").GetGuid(), result.GetProperty("code").GetString()!);
    }

    [Test]
    public async Task AdminCreatesListsAndRevokesWithoutExposingSecrets()
    {
        var admin = await AddUser("admin", admin:true);
        var member = await AddUser("member");
        Fails(403, () => Invites(member.Id).List());
        Fails(403, () => Invites(member.Id).Create(new("Test",1,24)));
        Fails(400, () => Invites(admin.Id).Create(new("Test",0,24)));
        Fails(400, () => Invites(admin.Id).Create(new("Test",1,0)));
        var (id,code) = await Create(admin.Id);
        var row = await Db.RegistrationInvites.AsNoTracking().SingleAsync();
        Assert.That(code.Length, Is.EqualTo(48));
        Assert.That(row.CodeHash.Length, Is.EqualTo(64));
        Assert.That(row.CodeHash, Is.Not.EqualTo(code));
        var list = JsonSerializer.SerializeToElement(await Invites(admin.Id).List());
        Assert.That(list.GetProperty("total").GetInt32(), Is.EqualTo(1));
        Assert.That(list.ToString(), Does.Not.Contain(code).And.Not.Contain(row.CodeHash));
        Fails(403, () => Invites(member.Id).Revoke(id));
        await Invites(admin.Id).Revoke(id);
        await Invites(admin.Id).Revoke(id);
        Assert.That((await Db.RegistrationInvites.AsNoTracking().SingleAsync()).RevokedAtUtc, Is.Not.Null);
        Assert.That(await Db.AuditLog.CountAsync(a => a.Action == "invite.create"), Is.EqualTo(1));
        Assert.That(await Db.AuditLog.CountAsync(a => a.Action == "invite.revoke"), Is.EqualTo(1));
    }

    [Test]
    public async Task InviteRegistrationRollsBackOnFailureAndEnforcesUsageLimit()
    {
        var admin = await AddUser("admin", admin:true);
        await Spaces(admin.Id).Policy(new ServerPolicy { RegistrationMode = RegistrationMode.InviteOnly });
        var (id,code) = await Create(admin.Id);
        async Task<int> Used() => await Db.RegistrationInvites.Where(x => x.Id == id).Select(x => x.UsedCount).SingleAsync();
        Assert.That(((ObjectResult)(await Auth().Register(Request("alice"))).Result!).StatusCode, Is.EqualTo(403));
        Assert.That(((ObjectResult)(await Auth().Register(Request("alice",new string('a',48)))).Result!).StatusCode, Is.EqualTo(403));
        Assert.That(await Used(), Is.Zero);
        var duplicate = await Auth().Register(Request("admin",code));
        Assert.That(((ObjectResult)duplicate.Result!).StatusCode, Is.EqualTo(400));
        Assert.That(await Used(), Is.Zero);
        Assert.That((await Auth().Register(Request("alice",code.ToUpperInvariant()))).Result, Is.TypeOf<OkObjectResult>());
        Assert.That(await Used(), Is.EqualTo(1));
        var registrations = JsonSerializer.SerializeToElement(await Invites(admin.Id).Users(id));
        Assert.That(registrations.GetProperty("items")[0].GetProperty("UserName").GetString(), Is.EqualTo("alice"));
        Assert.That(registrations.GetProperty("untracked").GetInt32(), Is.Zero);
        Assert.That(((ObjectResult)(await Auth().Register(Request("bob",code))).Result!).StatusCode, Is.EqualTo(403));
        Assert.That(await Db.Users.CountAsync(), Is.EqualTo(2));
        Assert.That(await Db.DeviceSessions.CountAsync(), Is.EqualTo(1));
    }

    [Test]
    public async Task RegistrationRejectsExpiredRevokedAndClosedInvitesButOpenModeDoesNotConsumeCodes()
    {
        var admin = await AddUser("admin", admin:true);
        await Spaces(admin.Id).Policy(new ServerPolicy { RegistrationMode = RegistrationMode.InviteOnly });
        var (expiredId,expired) = await Create(admin.Id);
        await Db.RegistrationInvites.Where(x => x.Id == expiredId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        var (revokedId,revoked) = await Create(admin.Id);
        await Invites(admin.Id).Revoke(revokedId);
        var (_,valid) = await Create(admin.Id);
        foreach (var code in new[]{expired,revoked})
            Assert.That(((ObjectResult)(await Auth().Register(Request("alice",code))).Result!).StatusCode, Is.EqualTo(403));
        await Spaces(admin.Id).Policy(new ServerPolicy { RegistrationMode = RegistrationMode.Closed });
        Assert.That(((ObjectResult)(await Auth().Register(Request("alice",valid))).Result!).StatusCode, Is.EqualTo(403));
        await Spaces(admin.Id).Policy(new ServerPolicy { RegistrationMode = RegistrationMode.Open });
        Assert.That((await Auth().Register(Request("alice",valid))).Result, Is.TypeOf<OkObjectResult>());
        Assert.That(await Db.RegistrationInvites.SumAsync(x => x.UsedCount), Is.Zero);
    }

    [TestCase("{\"AllowRegistration\":false}", RegistrationMode.Closed)]
    [TestCase("{\"AllowRegistration\":true}", RegistrationMode.Open)]
    [TestCase("{\"RegistrationMode\":2,\"AllowRegistration\":false}", RegistrationMode.InviteOnly)]
    [TestCase("{\"AllowRegistration\":false,\"RegistrationMode\":2}", RegistrationMode.InviteOnly)]
    public void LegacyPolicyAndExplicitModesDeserialize(string json, RegistrationMode mode)
    {
        Assert.That(JsonSerializer.Deserialize<ServerPolicy>(json)!.RegistrationMode, Is.EqualTo(mode));
    }
}
