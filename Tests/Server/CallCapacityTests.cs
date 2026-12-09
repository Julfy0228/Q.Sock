using NUnit.Framework;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Services;

namespace Q.Sock.Tests.Server;

/// <summary>
/// Проверка лимитов участников по ТЗ: P2P — 12 подключений, SFU — 30.
/// P2P-режим эмулируется фикстурой без настроенного LiveKit.
/// </summary>
[TestFixture]
[Category("Unit")]
internal sealed class CallCapacityTests
{
    [Test]
    public async Task P2PModeRejectsThirteenthParticipant()
    {
        await using var fixture = new ServerFixture(configureMedia: false);
        await fixture.Initialize();
        Assert.That(fixture.Get<LiveKitService>().Configured, Is.False,
            "Фикстура без LiveKit должна эмулировать режим P2P.");
        await CheckCapacityAsync(fixture, limit: 12);
    }

    [Test]
    public async Task SfuModeRejectsThirtyFirstParticipant()
    {
        await using var fixture = new ServerFixture(configureMedia: true);
        await fixture.Initialize();
        Assert.That(fixture.Get<LiveKitService>().Configured, Is.True,
            "Фикстура с LiveKit должна эмулировать режим SFU.");
        await CheckCapacityAsync(fixture, limit: 30);
    }

    private static async Task CheckCapacityAsync(ServerFixture fixture, int limit)
    {
        var db = fixture.Get<ChatDbContext>();
        var calls = fixture.Get<CallService>();
        var presence = fixture.Get<CallPresence>();
        var users = new List<UserEntity>();
        for (var index = 0; index < limit + 2; index++)
            users.Add(await fixture.AddUser("capacity-" + index));
        var owner = users[0];
        var chat = Guid.NewGuid();
        db.Chats.Add(new() { Id = chat, OwnerId = owner.Id, Name = "Capacity discussion" });
        db.ChatParticipants.Add(new() { ChatId = chat, UserId = owner.Id, Role = "owner" });
        foreach (var user in users.Skip(1))
            db.ChatParticipants.Add(new() { ChatId = chat, UserId = user.Id });
        await db.SaveChangesAsync();

        var call = await calls.Start(owner.Id, new() { ChatId = chat });

        for (var index = 0; index < limit; index++)
        {
            var user = users[index];
            await calls.Join(call.Id, user.Id, "connection-" + index, Guid.NewGuid());
        }
        Assert.That(presence.Peers.Values.Count(peer => peer.CallId == call.Id), Is.EqualTo(limit),
            $"В режиме {(fixture.Get<LiveKitService>().Configured ? "SFU" : "P2P")} должно поддерживаться {limit} участников.");

        var overflow = users[limit];
        await ApiAssert.Status(409, () =>
            calls.Join(call.Id, overflow.Id, "connection-overflow", Guid.NewGuid())
        );
    }
}
