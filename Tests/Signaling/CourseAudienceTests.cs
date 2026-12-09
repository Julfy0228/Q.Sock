using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.Tests.Signaling;

/// <summary>
/// Адресные приглашения подгруппам и потокам Moodle без повторов.
/// Запускается сценарием Tests/moodle_smoke.py: путь к входному JSON-файлу передаётся
/// в переменной окружения QSOCK_COURSE_AUDIENCE_FILE (замена прежней передачи через stdin).
/// </summary>
[TestFixture]
[Explicit("Запускается сценарием moodle_smoke.py через QSOCK_COURSE_AUDIENCE_FILE")]
internal sealed class CourseAudienceTests
{
    [Test]
    [Category("Integration")]
    public async Task CourseAudienceReceivesAddressedCallsWithoutDuplicates()
    {
        var address = SignalingFixture.Address;
        var inputPath = Environment.GetEnvironmentVariable("QSOCK_COURSE_AUDIENCE_FILE");
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
            Assert.Fail(
                "Не задан входной файл QSOCK_COURSE_AUDIENCE_FILE. Сценарий moodle_smoke.py готовит "
                + "JSON с учётными данными teacher/invited/excluded, маршрутом и вариантами вызова."
            );
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(inputPath!));
        var input = document.RootElement;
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
            Assert.That(
                eventReceived.GetProperty("id").GetGuid(),
                Is.EqualTo(call.Id),
                "Получено неверное приглашение."
            );
            await Task.Delay(350);
            Assert.That(
                incoming.Reader.TryRead(out _) || unexpected.Reader.TryRead(out _),
                Is.False,
                "Отправлено повторное или лишнее приглашение."
            );
            await teacher.Mutate($"api/calls/{call.Id}/end", HttpMethod.Post);
        }
    }
}
