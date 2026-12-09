using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Signaling;

[TestFixture]
[Category("Integration")]
internal sealed class CallSignalingTests
{
    [Test]
    public async Task PersonalCallRingsPeerIgnoresFiltersAndDismissesSecondDeviceInvitation()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");
        await using var charlie = await TestUser.Create(address, "Charlie");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var directId = direct.GetProperty("id").GetGuid();
        var call = await alice.Client.Post<CallInfo>(
            "api/calls",
            new CallRequest
            {
                ChatId = directId,
                RingAll = false,
                RingUserIds = [charlie.Profile.Id],
                ExcludedUserIds = [bob.Profile.Id],
            }
        );
        Assert.That(
            (await bob.NextCall()).GetProperty("id").GetGuid() == call.Id,
            "Личный звонок должен вызывать собеседника независимо от фильтров."
        );
        await charlie.ExpectNoCall();

        await alice.Join(call.Id);
        await using var bobsOtherDevice = new MessengerClient(address);
        await bobsOtherDevice.Login(
            bob.Profile.UserName,
            "test-only-Password49",
            Guid.NewGuid().ToString(),
            "Second signaling device",
            register: false
        );
        var answered = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        bobsOtherDevice.IncomingCallAnswered += id => answered.TrySetResult(id);
        await bobsOtherDevice.Connect();
        await bob.Join(call.Id);
        Assert.That(await answered.Task.WaitAsync(TimeSpan.FromSeconds(3)) == call.Id,
            "Ответ на звонок должен снять приглашение на втором устройстве пользователя.");

        await ExpectHubDenied(() => charlie.Join(call.Id));
        await ExpectDenied(
            () => alice.Client.Mutate($"api/calls/{call.Id}/members/{bob.Profile.Id}/mute", HttpMethod.Post),
            HttpStatusCode.BadRequest
        );

        await bob.Client.Mutate($"api/calls/{call.Id}/end", HttpMethod.Post);
        Assert.That(
            (await alice.Client.Get<CallInfo>($"api/calls/{call.Id}")).Status == "ended",
            "Оба участника могут завершить личный звонок."
        );
    }

    [Test]
    public async Task RtcSignalCarriesGenuineSenderAndOutsiderIsDenied()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");
        await using var charlie = await TestUser.Create(address, "Charlie");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var call = await alice.Client.Post<CallInfo>(
            "api/calls",
            new CallRequest { ChatId = direct.GetProperty("id").GetGuid() }
        );
        await alice.Join(call.Id);
        await bob.Join(call.Id);

        var signals = Channel.CreateUnbounded<JsonElement>();
        using var signalSubscription = bob.Client.Connection!.On<JsonElement>(
            "RtcSignal",
            value => signals.Writer.TryWrite(value)
        );
        await alice.Client.Connection!.InvokeAsync(
            "Signal",
            bob.Client.Connection!.ConnectionId!,
            "candidate",
            new { candidate = "test-only" }
        );
        var signal = await signals.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        Assert.That(
            signal.GetProperty("from").GetString() == alice.Client.Connection!.ConnectionId,
            "Сигнал должен содержать подлинного отправителя."
        );

        await ExpectHubDenied(() =>
            charlie.Client.Connection!.InvokeAsync(
                "Signal",
                bob.Client.Connection!.ConnectionId!,
                "candidate",
                new { candidate = "outsider" }
            )
        );
        await bob.Client.Mutate($"api/calls/{call.Id}/end", HttpMethod.Post);
        await bob.NextCall();
    }

    [Test]
    public async Task ResumableCallSurvivesDisconnectAndExplicitLeaveEndsIt()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");

        var direct = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
        );
        var resumable = await alice.Client.Post<CallInfo>(
            "api/calls",
            new CallRequest { ChatId = direct.GetProperty("id").GetGuid() }
        );
        await alice.Join(resumable.Id);
        var connection = alice.Client.Connection!;
        await connection.StopAsync();
        await Task.Delay(250);
        Assert.That(
            (await alice.Client.Get<CallInfo>($"api/calls/{resumable.Id}")).Status == "live",
            "Потеря последнего соединения должна сохранять звонок для переподключения."
        );
        await connection.StartAsync();
        await alice.Join(resumable.Id);
        await connection.InvokeAsync("LeaveCall");
        Assert.That(
            (await alice.Client.Get<CallInfo>($"api/calls/{resumable.Id}")).Status == "ended",
            "Явный выход последнего участника должен завершать звонок."
        );
        await bob.NextCall();
    }

    [Test]
    public async Task GroupCallRingsOnlySelectedParticipantAndDenySharePersists()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");
        await using var charlie = await TestUser.Create(address, "Charlie");

        var group = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat
            {
                Name = "Signaling test",
                Type = "group",
                UserIds = [bob.Profile.Id, charlie.Profile.Id],
            }
        );
        var groupId = group.GetProperty("id").GetGuid();
        var groupCall = await alice.Client.Post<CallInfo>(
            "api/calls",
            new CallRequest
            {
                ChatId = groupId,
                RingAll = false,
                RingUserIds = [bob.Profile.Id],
            }
        );
        Assert.That(
            (await bob.NextCall()).GetProperty("id").GetGuid() == groupCall.Id,
            "Выборочный групповой вызов должен вызвать выбранного участника."
        );
        await charlie.ExpectNoCall();

        await alice.Join(groupCall.Id);
        await bob.Join(groupCall.Id);
        await alice.Client.Mutate(
            $"api/calls/{groupCall.Id}/members/{bob.Profile.Id}/deny-share",
            HttpMethod.Post
        );
        await bob.Client.Connection!.InvokeAsync("LeaveCall");
        var rejoined = await bob.Join(groupCall.Id);
        Assert.That(
            !rejoined.GetProperty("canShare").GetBoolean(),
            "Повторное подключение не должно снимать запрет демонстрации."
        );
        await alice.Client.Mutate($"api/calls/{groupCall.Id}/end", HttpMethod.Post);
    }

    [Test]
    public async Task RoomCallStaysSilentAndRevokedAccessDisconnectsParticipant()
    {
        var address = SignalingFixture.Address;
        await using var alice = await TestUser.Create(address, "Alice");
        await using var bob = await TestUser.Create(address, "Bob");

        var guild = await alice.Client.Post<JsonElement>("api/guilds", new NamedRequest { Name = "Voice room test" });
        var guildId = guild.GetProperty("id").GetGuid();
        await alice.Client.Mutate(
            $"api/guilds/{guildId}/members/{bob.Profile.Id}",
            HttpMethod.Put,
            new MemberUpdate()
        );
        var room = await alice.Client.Post<JsonElement>(
            "api/chats",
            new CreateChat
            {
                Type = "room",
                GuildId = guildId,
                Name = "Комната",
            }
        );
        var roomCall = await alice.Client.Post<CallInfo>(
            "api/calls",
            new CallRequest { ChatId = room.GetProperty("id").GetGuid(), RingAll = true }
        );
        await bob.ExpectNoCall();

        await alice.Join(roomCall.Id);
        await bob.Join(roomCall.Id);
        var departed = new TaskCompletionSource();
        using var leftSubscription = alice.Client.Connection!.On<JsonElement>(
            "PeerLeft",
            value =>
            {
                if (value.GetProperty("connectionId").GetString() == bob.Client.Connection!.ConnectionId)
                    departed.TrySetResult();
            }
        );
        await alice.Client.Mutate(
            $"api/chats/{roomCall.ChatId}/members/{bob.Profile.Id}",
            HttpMethod.Put,
            new MemberUpdate { CanConnect = false }
        );
        await departed.Task.WaitAsync(TimeSpan.FromSeconds(6));
        await ExpectHubDenied(() => bob.Join(roomCall.Id));

        var remaining = await alice.Client.Get<JsonElement[]>($"api/calls/{roomCall.Id}/members");
        Assert.That(
            remaining.Length == 1 && remaining[0].GetProperty("userId").GetGuid() == alice.Profile.Id,
            "Отзыв доступа должен отключать участника действующего звонка."
        );

        await alice.Client.Connection!.InvokeAsync("LeaveCall");
        Assert.That(
            (await alice.Client.Get<CallInfo>($"api/calls/{roomCall.Id}")).Status == "ended"
                && (await alice.Client.Get<CallInfo[]>("api/calls")).All(call => call.Id != roomCall.Id),
            "Пустая комната должна завершиться и исчезнуть из списка текущих звонков."
        );
    }

    private static async Task ExpectHubDenied(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (HubException)
        {
            return;
        }
        Assert.Fail("Сервер разрешил недопустимую команду SignalR.");
    }

    private static async Task ExpectDenied(Func<Task> action, HttpStatusCode expected)
    {
        try
        {
            await action();
        }
        catch (HttpRequestException exception) when (exception.StatusCode == expected)
        {
            return;
        }
        Assert.Fail($"Ожидался HTTP {(int)expected}.");
    }
}
