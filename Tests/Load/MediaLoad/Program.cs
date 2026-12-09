using System.Diagnostics;
using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.Load.MediaLoad;

/// <summary>
/// Нагрузочное испытание медиасвязи по ТЗ: авторизация в Q.Sock, вход в звонок через
/// SignalR, получение медиатокена, подключения участников к LiveKit и отказ 31-му.
///
/// Что реально проверяет инструмент:
///   1) N участников (по умолчанию 30) регистрируются, входят в голосовую комнату через
///      SignalR (JoinCall) и получают валидный короткоживущий медиатокен JWT;
///   2) подключение (N+1)-го участника отклоняется сервером с кодом 409 (лимит SFU);
///   3) публикация НАСТОЯЩИХ медиапотоков выполняется официальным LiveKit CLI
///      (livekit-cli publish), если он найден в PATH. Если CLI не установлен,
///      инструмент ЯВНО сообщает, что передача медиаданных не выполнялась, и не
///      выдаёт создание токенов или вход в Room за доказательство передачи.
///
/// Синтетическая видеодорожка не доказывает работу захвата экрана конкретного клиента;
/// она проверяет пропускную способность SFU. Для ступенчатой нагрузки 5/15/30
/// используйте Tests/Load/load_livekit.ps1 на разрешённом стенде.
/// </summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        var server = args.ElementAtOrDefault(0)
            ?? Environment.GetEnvironmentVariable("QSOCK_TEST_URL")
            ?? "http://127.0.0.1:5210";
        var participants = args.Length > 1 && int.TryParse(args[1], out var parsed) ? parsed : 30;
        Console.WriteLine($"Адрес Q.Sock: {server}; участников: {participants} + 1 на отказ.");

        var users = new List<MessengerClient>();
        try
        {
            var owner = new MessengerClient(server);
            await LoginWithRetryAsync(owner, "MediaLoad owner");
            users.Add(owner);
            var ownerProfile = await owner.Get<Q.Sock.Shared.Models.Profile>("api/me");

            var guild = await owner.Post<JsonElement>("api/guilds", new NamedRequest { Name = "MediaLoad room" });
            var guildId = guild.GetProperty("id").GetGuid();
            var participantIds = new List<Guid>();

            for (var index = 0; index < participants - 1; index++)
            {
                var client = new MessengerClient(server);
                await LoginWithRetryAsync(client, $"MediaLoad participant {index}");
                var profile = await client.Get<Q.Sock.Shared.Models.Profile>("api/me");
                participantIds.Add(profile.Id);
                users.Add(client);
            }
            foreach (var participantId in participantIds)
            {
                await owner.Mutate(
                    $"api/guilds/{guildId}/members/{participantId}",
                    HttpMethod.Put,
                    new MemberUpdate()
                );
            }

            var room = await owner.Post<JsonElement>("api/chats", new CreateChat
            {
                Type = "room",
                GuildId = guildId,
                Name = "Нагрузочная комната",
            });
            var call = await owner.Post<CallInfo>("api/calls", new CallRequest
            {
                ChatId = room.GetProperty("id").GetGuid(),
                RingAll = false,
            });

            var tokens = 0;
            foreach (var client in users)
            {
                await client.Connect();
                try
                {
                    await client.Connection!.InvokeAsync<JsonElement>("JoinCall", call.Id);
                }
                catch (Microsoft.AspNetCore.SignalR.HubException exception) when (exception.Message.Contains("поддерживается"))
                {
                    Console.WriteLine(
                        "ОГРАНИЧЕНИЕ СТЕНДА: сервер отклонил подключение из-за лимита участников.\n" +
                        "Стенд работает без настроенного LiveKit (режим P2P, лимит 12). Для SFU-лимита 30\n" +
                        "задайте серверу LiveKit:Url, LiveKit:ApiKey и LiveKit:ApiSecret (см. Deployment/LiveKit-SFU.md)\n" +
                        $"и повторите запуск. Причина: {exception.Message}"
                    );
                    return 7;
                }
                JsonElement response;
                try
                {
                    response = await client.Post<JsonElement>($"api/calls/{call.Id}/media-token", null!);
                }
                catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable)
                {
                    Console.WriteLine(
                        "ОГРАНИЧЕНИЕ СТЕНДА: медиатокен недоступен (HTTP 503) — сервер работает без настроенного LiveKit.\n" +
                        "Нагрузочное испытание медиасвязи требует SFU: задайте серверу LiveKit:Url, LiveKit:ApiKey\n" +
                        "и LiveKit:ApiSecret (см. Deployment/LiveKit-SFU.md) на разрешённом стенде и повторите запуск.\n" +
                        $"Причина: {exception.Message}"
                    );
                    return 8;
                }
                var tokenString = response.GetProperty("Token").GetString()!;
                if (tokenString.Split('.').Length != 3)
                {
                    Console.WriteLine("FAIL: медиатокен не является корректным JWT.");
                    return 6;
                }
                tokens++;
            }
            Console.WriteLine($"PASS: {tokens} участников вошли в звонок и получили валидные медиатокены.");

            var overflow = new MessengerClient(server);
            await LoginWithRetryAsync(overflow, "MediaLoad overflow");
            var joined = false;
            try
            {
                await overflow.Connect();
                await overflow.Connection!.InvokeAsync<JsonElement>("JoinCall", call.Id);
                joined = true;
            }
            catch (Microsoft.AspNetCore.SignalR.HubException exception) when (exception.Message.Contains("поддерживается"))
            {
                Console.WriteLine("PASS: превышение лимита участников отклонено сервером (лимит SFU).");
            }
            if (joined)
            {
                Console.WriteLine("FAIL: превышение лимита участников было разрешено сервером.");
                return 3;
            }

            var token = await owner.Post<JsonElement>($"api/calls/{call.Id}/media-token", null!);
            var jwt = token.GetProperty("Token").GetString()!;
            var liveKitUrl = Environment.GetEnvironmentVariable("QSOCK_LIVEKIT_URL") ?? "wss://media.example.test";
            var cli = FindLiveKitCli();
            if (cli is null)
            {
                Console.WriteLine(
                    "ИЗВЕСТНОЕ ОГРАНИЧЕНИЕ: LiveKit CLI (livekit-cli/lk) не найден в PATH.\n" +
                    "Передача реальных медиаданных НЕ выполнялась; токены и вход в звонок — не доказательство передачи.\n" +
                    "Установите LiveKit CLI (https://docs.livekit.io/home/cli/cli/), задайте QSOCK_LIVEKIT_URL\n" +
                    "и повторите запуск, либо используйте Tests/Load/load_livekit.ps1 на разрешённом стенде."
                );
                return 4;
            }
            Console.WriteLine($"Запуск публикации медиапотока через {cli} на {liveKitUrl}...");
            var publish = Process.Start(new ProcessStartInfo
            {
                FileName = cli,
                Arguments = $"publish --url {liveKitUrl} --token {jwt} --audio --video",
                UseShellExecute = false,
            })!;
            await publish.WaitForExitAsync();
            Console.WriteLine(publish.ExitCode == 0
                ? "PASS: синтетические аудио и видео опубликованы через официальный LiveKit CLI."
                : $"FAIL: livekit-cli завершился с кодом {publish.ExitCode}.");
            return publish.ExitCode == 0 ? 0 : 5;
        }
        finally
        {
            foreach (var client in users)
                await client.DisposeAsync();
        }
    }

    /// <summary>
    /// Вход с повторными попытками: политика auth ограничивает 30 запросов в минуту
    /// с одного адреса, поэтому при регистрации 30+ участников вероятен ответ 503
    /// (отклонение лимитировщиком). Повторяем с паузой вместо аварийного выхода.
    /// </summary>
    private static async Task LoginWithRetryAsync(MessengerClient client, string deviceName)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await client.Login(
                    "media-load-" + Guid.NewGuid().ToString("N")[..8],
                    "Load-Password-49",
                    Guid.NewGuid().ToString(),
                    deviceName,
                    register: true
                );
                return;
            }
            catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable && attempt < 15)
            {
                Console.WriteLine($"Лимит авторизации (HTTP 503), попытка {attempt + 1}/15: ждём 10 c...");
                await Task.Delay(TimeSpan.FromSeconds(10));
            }
        }
    }

    private static string? FindLiveKitCli()
    {
        foreach (var name in new[] { "livekit-cli", "lk" })
        {
            try
            {
                var probe = Process.Start(new ProcessStartInfo
                {
                    FileName = "sh",
                    Arguments = $"-c \"command -v {name}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                });
                if (probe?.StandardOutput.ReadToEnd() is { Length: > 0 })
                    return name;
            }
            catch (Exception)
            {
                // Инструмент недоступен в текущем окружении.
            }
        }
        return null;
    }
}
