using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Signaling;

internal static class Program
{
    private static async Task CheckCourseAudience(string address)
    {
        var input = JsonDocument.Parse(await Console.In.ReadToEndAsync()).RootElement;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        await using var teacher = new MessengerClient(address);
        await using var invited = new MessengerClient(address);
        await using var excluded = new MessengerClient(address);
        var clients = new[] { (teacher, "teacher"), (invited, "invited"), (excluded, "excluded") };
        foreach (var (client, name) in clients)
        {
            client.Restore(input.GetProperty(name).Deserialize<Q.Sock.Shared.Models.Auth.AuthResponse>(options)!);
            await client.Connect();
        }

        var incoming = Channel.CreateUnbounded<JsonElement>();
        var unexpected = Channel.CreateUnbounded<JsonElement>();
        invited.IncomingCall += call => incoming.Writer.TryWrite(call);
        excluded.IncomingCall += call => unexpected.Writer.TryWrite(call);
        var route = input.GetProperty("route").GetString()!;
        foreach (var test in input.GetProperty("cases").EnumerateArray())
        {
            var call = await teacher.Post<CallInfo>(route, test.GetProperty("request"));
            var eventReceived = await incoming.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            if (eventReceived.GetProperty("id").GetGuid() != call.Id)
                throw new InvalidOperationException("Получено неверное приглашение.");
            await Task.Delay(350);
            if (incoming.Reader.TryRead(out _) || unexpected.Reader.TryRead(out _))
                throw new InvalidOperationException("Отправлено повторное или лишнее приглашение.");
            await teacher.Mutate($"api/calls/{call.Id}/end", HttpMethod.Post);
        }
        Console.WriteLine("PASS: подгруппа и поток получают адресные звонки без повторов.");
    }

    private static async Task Main(string[] args)
    {
        if (args is ["--course-audience", var server])
        {
            await CheckCourseAudience(server);
            return;
        }
        var address = args.FirstOrDefault() ?? "http://127.0.0.1:5210";
        var alice = await TestUser.Create(address, "Alice");
        var bob = await TestUser.Create(address, "Bob");
        var charlie = await TestUser.Create(address, "Charlie");
        try
        {
            var direct = await alice.Client.Post<JsonElement>(
                "api/chats",
                new CreateChat { Type = "direct", UserIds = [bob.Profile.Id] }
            );
            var directId = direct.GetProperty("id").GetGuid();
            var changes = Channel.CreateUnbounded<JsonElement>();
            using var changeSubscription = bob.Client.Connection!.On<JsonElement>(
                "Changed",
                change => changes.Writer.TryWrite(change)
            );
            var message = await alice.Client.Post<JsonElement>(
                $"api/chats/{directId}/messages",
                new SendMessageRequest { Text = "Realtime delivery", ClientOperationId = Guid.NewGuid() }
            );
            using var deliveryDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            JsonElement notification;
            do
            {
                notification = await changes.Reader.ReadAsync(deliveryDeadline.Token);
            } while (notification.GetProperty("kind").GetString() != "message");
            Check(
                notification.GetProperty("chatId").GetGuid() == directId
                    && notification.GetProperty("value").GetProperty("id").GetGuid()
                        == message.GetProperty("id").GetGuid(),
                "Участник чата должен сразу получить событие нового сообщения."
            );
            Check(
                (await alice.Client.Get<ChatInfo[]>("api/chats")).Single(chat => chat.Id == directId).Name
                    == bob.Profile.UserName,
                "Название личного чата должно показывать собеседника."
            );
            var originalId = message.GetProperty("id").GetGuid();
            await alice.Client.Post<JsonElement>(
                $"api/chats/{directId}/messages",
                new SendMessageRequest { Text = "A later message", ClientOperationId = Guid.NewGuid() }
            );
            var offset = await bob.Client.Get<int>($"api/chats/{directId}/messages/{originalId}/offset");
            var original = await bob.Client.Get<ChatMessage[]>($"api/chats/{directId}/messages?offset={offset}");
            Check(offset == 1 && original.Single().Id == originalId,
                "Переход из поиска должен приводить к исходному сообщению.");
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
            Check(
                (await bob.NextCall()).GetProperty("id").GetGuid() == call.Id,
                "Личный звонок должен вызывать собеседника независимо от фильтров."
            );
            await charlie.ExpectNoCall();
            await alice.Join(call.Id);
            await using var bobsOtherDevice = new MessengerClient(address);
            await bobsOtherDevice.Login(bob.Profile.UserName, "test-only-Password49",
                Guid.NewGuid().ToString(), "Second signaling device", register: false);
            var answered = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            bobsOtherDevice.IncomingCallAnswered += id => answered.TrySetResult(id);
            await bobsOtherDevice.Connect();
            await bob.Join(call.Id);
            Check(await answered.Task.WaitAsync(TimeSpan.FromSeconds(3)) == call.Id,
                "Ответ на звонок должен снять приглашение на втором устройстве пользователя.");
            await ExpectHubDenied(() => charlie.Join(call.Id));
            await ExpectDenied(
                () =>
                    alice.Client.Mutate(
                        $"api/calls/{call.Id}/members/{bob.Profile.Id}/mute",
                        HttpMethod.Post
                    ),
                HttpStatusCode.BadRequest
            );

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
            Check(
                signal.GetProperty("from").GetString() == alice.Client.Connection!.ConnectionId,
                "Сигнал должен содержать подлинного отправителя."
            );
            await ExpectHubDenied(() =>
                charlie.Client.Connection!.InvokeAsync(
                    "Signal",
                    bob.Client.Connection.ConnectionId!,
                    "candidate",
                    new { candidate = "outsider" }
                )
            );
            await bob.Client.Mutate($"api/calls/{call.Id}/end", HttpMethod.Post);
            Check(
                (await alice.Client.Get<CallInfo>($"api/calls/{call.Id}")).Status == "ended",
                "Оба участника могут завершить личный звонок."
            );

            var resumable = await alice.Client.Post<CallInfo>("api/calls", new CallRequest { ChatId = directId });
            await alice.Join(resumable.Id);
            var connection = alice.Client.Connection!;
            await connection.StopAsync();
            await Task.Delay(250);
            Check((await alice.Client.Get<CallInfo>($"api/calls/{resumable.Id}")).Status == "live",
                "Потеря последнего соединения должна сохранять звонок для переподключения.");
            await connection.StartAsync();
            await alice.Join(resumable.Id);
            await connection.InvokeAsync("LeaveCall");
            Check((await alice.Client.Get<CallInfo>($"api/calls/{resumable.Id}")).Status == "ended",
                "Явный выход последнего участника должен завершать звонок.");
            await bob.NextCall();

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
            Check(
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
            Check(
                !rejoined.GetProperty("canShare").GetBoolean(),
                "Повторное подключение не должно снимать запрет демонстрации."
            );
            await alice.Client.Mutate($"api/calls/{groupCall.Id}/end", HttpMethod.Post);

            var guild = await alice.Client.Post<JsonElement>(
                "api/guilds",
                new NamedRequest { Name = "Voice room test" }
            );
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
                    if (
                        value.GetProperty("connectionId").GetString() == bob.Client.Connection!.ConnectionId
                    )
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
            Check(
                remaining.Length == 1 && remaining[0].GetProperty("userId").GetGuid() == alice.Profile.Id,
                "Отзыв доступа должен отключать участника действующего звонка."
            );
            await alice.Client.Connection!.InvokeAsync("LeaveCall");
            Check(
                (await alice.Client.Get<CallInfo>($"api/calls/{roomCall.Id}")).Status == "ended"
                    && (await alice.Client.Get<CallInfo[]>("api/calls")).All(call => call.Id != roomCall.Id),
                "Пустая комната должна завершиться и исчезнуть из списка текущих звонков."
            );
            Console.WriteLine(
                "PASS: personal naming and ringing, recipient end, group selection, room silence, scoped signaling, moderation persistence, live access revocation."
            );
        }
        finally
        {
            await alice.Client.DisposeAsync();
            await bob.Client.DisposeAsync();
            await charlie.Client.DisposeAsync();
        }

        static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(message);
        }

        static async Task ExpectHubDenied(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (HubException)
            {
                return;
            }
            throw new InvalidOperationException("Сервер разрешил недопустимую команду SignalR.");
        }

        static async Task ExpectDenied(Func<Task> action, HttpStatusCode expected)
        {
            try
            {
                await action();
            }
            catch (HttpRequestException exception) when (exception.StatusCode == expected)
            {
                return;
            }
            throw new InvalidOperationException($"Ожидался HTTP {(int)expected}.");
        }
    }
}
