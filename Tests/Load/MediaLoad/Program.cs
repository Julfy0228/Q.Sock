using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Load.MediaLoad;

/// <summary>
/// Интеграционное нагрузочное испытание медиасвязи по ТЗ.
///
/// Что делает инструмент:
///  1) проверяет доступность node, медиаклиента и SFU ДО массовой регистрации;
///  2) подготавливает 31 полноценного участника пространства/звонка (+ 1 постороннего
///     для отдельной негативной проверки доступа) с учётом лимита авторизации;
///  3) подключает 30 участников к звонку через SignalR (JoinCall) и по одному
///     запускает WebRTC-медиаклиента (node media_client.mjs на LiveKit Node SDK)
///     с ГОТОВЫМ короткоживущим JWT Q.Sock (токен передаётся через stdin, не в
///     командной строке; новые токены запрашиваются непосредственно перед
///     подключением каждого участника);
///  4) фиксирует отказ 31-го участника именно по лимиту, отдельную проверку —
///     посторонний пользователь отклоняется по доступу;
///  5) измеряет время установления медиасвязи, публикации дорожек, подписки и
///     реально принятые кадры видео/звука;
///  6) снимает нагрузку: останавливает медиаклиенты, завершает звонок и
///     освобождает все SignalR-клиенты в finally.
///
/// Чего инструмент НЕ измеряет: сквозную задержку аудио/видео/демонстрации
/// (в токенах Q.Sock отключён data channel, поэтому методика измерения —
/// отдельная: маркированные кадры при синхронизированных часах; печатается
/// NOT MEASURED, а не подмена метрикой битрейта).
///
/// Коды возврата: 0 — пройдено; 4 — инструменты/стенд не готовы (node/SDK/SFU);
/// 5 — ошибки подготовки/участников; 6 — лимит/медиапроверки не пройдены.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record CallJoinInfo(string Url, string Token);

    private sealed class LoadUser(MessengerClient client, Profile profile, Guid sessionId)
    {
        public MessengerClient Client { get; } = client;
        public Profile Profile { get; } = profile;
        public Guid SessionId { get; } = sessionId;
        public string LiveKitIdentity => $"{Profile.Id:N}:{sessionId:N}";
    }

    private sealed record UserAccount(string UserName, string Password, string DeviceId, string DeviceName);

    private sealed class MediaClient
    {
        public required Process Process { get; init; }
        public required string Role { get; init; }
        public required string ExpectedIdentity { get; init; }
        public bool Connected;
        public double ConnectMs;
        public string? ConnectedIdentity;
        public string? ConnectedRoom;
        public int Published;
        public int Subscribed;
        public long VideoFrames;
        public long AudioFrames;
        public string? Error;
        public bool Finished;
        public double? FirstVideoFrameAt;
        public double? FirstAudioFrameAt;
        public DateTime StartedUtc { get; } = DateTime.UtcNow;
    }

    private static int Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 4;
        }
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
            Console.WriteLine("Получен Ctrl+C: останавливаем испытание и освобождаем ресурсы.");
        };
        try
        {
            return RunLoad(options, cancellation.Token).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            Console.WriteLine($"ОШИБКА ВЫПОЛНЕНИЯ ({error.GetType().Name}): {error.Message}");
            return 5;
        }
    }

    private static async Task<int> RunLoad(Options options, CancellationToken cancellation)
    {
        Console.WriteLine("MediaLoad Q.Sock — интеграционное испытание медиасвязи (SFU LiveKit)");
        Console.WriteLine($"Сервер Q.Sock: {options.Url}");
        Console.WriteLine($"Профиль: {options.Participants} участников (камеры {options.Cameras}x 640x360@15, " +
                          $"демонстрация {options.Screens}x 1280x720@5), отказ 31-му, длительность медиа {options.Duration:0} c.");

        // ---------- 0. Проверка инструментов ДО регистрации десятков участников ----------
        if (!await CheckNodeAsync(options, cancellation))
            return 4;
        var script = Path.GetFullPath(options.MediaScript
            ?? Path.Combine(Options.RepoRoot, "Tests", "Load", "MediaLoad", "media_client.mjs"));
        if (!File.Exists(script))
        {
            Console.WriteLine($"NOT RUN: не найден медиаклиент {script}.");
            return 4;
        }
        var sdkDirectory = Path.Combine(Path.GetDirectoryName(script)!, "node_modules", "@livekit", "rtc-node");
        if (!Directory.Exists(sdkDirectory))
        {
            Console.WriteLine(
                "NOT RUN: пакет @livekit/rtc-node не установлен. Выполните в папке Tests/Load/MediaLoad:\n" +
                "    npm install\nи повторите запуск.");
            return 4;
        }

        // ---------- 1. Ранняя проверка SFU одним владельцем ДО массовой регистрации ----------
        var prepWatch = Stopwatch.StartNew();
        var accounts = await PrepareAccounts(options, 1, new List<UserAccount>(), cancellation);
        var users = new List<LoadUser>();
        Guid callId;
        LoadUser owner;
        try
        {
            owner = await LoginAsync(options.Url, accounts[0], cancellation);
            users.Add(owner);
            var guild = await owner.Client.Post<JsonElement>("api/guilds", new NamedRequest { Name = "MediaLoad room" }, cancellation);
            var guildId = guild.GetProperty("id").GetGuid();
            var room = await owner.Client.Post<JsonElement>("api/chats", new CreateChat
            {
                Type = "room",
                GuildId = guildId,
                Name = "Нагрузочная комната",
            }, cancellation);
            var call = await owner.Client.Post<CallInfo>("api/calls", new CallRequest
            {
                ChatId = room.GetProperty("id").GetGuid(),
                RingAll = false,
            }, cancellation);
            callId = call.Id;
            await owner.Client.Connect(cancellation);
            await owner.Client.Connection!.InvokeAsync<JsonElement>("JoinCall", callId, cancellation);
            var probe = await RequestMediaTokenAsync(owner.Client, callId, cancellation);
            if (probe is null)
                return 4; // SFU не сконфигурирован — массовая регистрация не нужна.
            Console.WriteLine("SFU сконфигурирован: медиатокен получен, URL медиасервера из ответа Q.Sock.");

            // ---------- 2. Подготовка остальных участников (лимит auth: 30 запросов/мин с адреса) ----------
            accounts = await PrepareAccounts(options, options.Participants + 2, accounts, cancellation);
            foreach (var account in accounts.Skip(1))
                users.Add(await LoginAsync(options.Url, account, cancellation));
            Console.WriteLine($"Учётные записи готовы: {accounts.Count} за {prepWatch.Elapsed.TotalSeconds:0.0} c.");
            var participants = users.Take(options.Participants).ToList();
            var overflow = users[options.Participants];
            var outsider = users[^1];

            foreach (var user in users.Take(options.Participants + 1).Skip(1))
                await owner.Client.Mutate(
                    $"api/guilds/{guildId}/members/{user.Profile.Id}",
                    HttpMethod.Put,
                    new MemberUpdate(),
                    cancellation);

            // Демонстрация экрана требует права CanShare — выдаём участникам роли screen.
            foreach (var sharer in participants.Skip(options.Cameras).Take(options.Screens))
                await owner.Client.Mutate(
                    $"api/guilds/{guildId}/members/{sharer.Profile.Id}",
                    HttpMethod.Put,
                    new MemberUpdate { CanShare = true },
                    cancellation);

            // ---------- 2. SignalR: подключение остальных, JoinCall участников ----------
            foreach (var user in users.Skip(1))
                await user.Client.Connect(cancellation);
            foreach (var user in participants.Skip(1))
                await user.Client.Connection!.InvokeAsync<JsonElement>("JoinCall", callId, cancellation);

            // ---------- 3. Отказ 31-го участника именно по лимиту ----------
            // Проверка лимита применима только к полному профилю из 30 участников;
            // укороченные профили — техническая проверка инструмента, не приёмка.
            var limitChecked = options.Participants >= 30;
            var limitRejection = await TryJoinCallAsync(overflow, callId, cancellation);
            if (limitChecked)
            {
                if (limitRejection is null)
                {
                    Console.WriteLine("FAIL: 31-й участник был подключён к звонку — лимит не сработал.");
                    return 6;
                }
                Console.WriteLine($"PASS лимит: 31-й участник отклонён сервером: «{limitRejection.Message}».");
                if (!limitRejection.Message.Contains("поддерживается до 30 подключений"))
                    Console.WriteLine($"ВНИМАНИЕ: причина отказа отличается от ожидаемого лимита 30: {limitRejection.Message}");
            }
            else if (limitRejection is null)
            {
                Console.WriteLine($"ПРИМЕЧАНИЕ: сокращённый профиль ({options.Participants} < 30): подключён «избыточный» участник — проверка лимита не применяется.");
            }
            else
            {
                Console.WriteLine($"ВНИМАНИЕ: сокращённый профиль, но «избыточный» участник отклонён: «{limitRejection.Message}».");
            }

            // Отдельная негативная проверка: посторонний пользователь (не участник комнаты).
            var outsiderRejection = await TryJoinCallAsync(outsider, callId, cancellation);
            if (outsiderRejection is null)
                Console.WriteLine("FAIL: посторонний пользователь подключился к звонку без прав.");
            else
                Console.WriteLine($"PASS доступ: посторонний отклонён: «{outsiderRejection.Message}».");

            // 30 участников должны остаться активными после отказа 31-го.
            var stillActive = 0;
            foreach (var user in participants)
            {
                var active = await RequestMediaTokenAsync(user.Client, callId, cancellation);
                if (active is not null)
                    stillActive++;
            }
            Console.WriteLine($"Активных участников после отказа 31-го: {stillActive}/{options.Participants} " +
                              "(проверено повторным получением медиатокена — присутствие в звонке).");

            // ---------- 4. Медиаподключения 30 участников к LiveKit ----------
            var media = new List<MediaClient>();
            try
            {
                var mediaWatch = Stopwatch.StartNew();
                for (var index = 0; index < participants.Count; index++)
                {
                    var user = participants[index];
                    // Токен живёт 1 минуту — получаем непосредственно перед подключением.
                    var credentials = await RequestMediaTokenAsync(user.Client, callId, cancellation);
                    if (credentials is null)
                    {
                        Console.WriteLine($"FAIL: медиатокен для участника {index + 1} не получен.");
                        continue;
                    }
                    var liveKitUrl = options.LiveKitUrl ?? credentials.Url;
                    if (options.LiveKitUrl is not null)
                        Console.WriteLine($"ПРИМЕЧАНИЕ: адрес SFU переопределён параметром стенда: {options.LiveKitUrl}");
                    var claims = DecodeTokenClaims(credentials.Token);
                    if (claims is not { } claim || claim.Identity != user.LiveKitIdentity)
                    {
                        Console.WriteLine($"FAIL: identity токена ({claims?.Identity ?? "нет"}) не совпадает с ожидаемым {user.LiveKitIdentity}.");
                        continue;
                    }
                    var role = index < options.Cameras ? "camera"
                        : index < options.Cameras + options.Screens ? "screen"
                        : "listener";
                    media.Add(await StartMediaClientAsync(options, script, liveKitUrl, credentials.Token,
                        role, user.LiveKitIdentity, cancellation));
                }
                var connected = await Task.WhenAll(media.Select(client => WaitForConnectedAsync(client,
                    TimeSpan.FromSeconds(options.ConnectTimeoutSeconds), cancellation)));
                var connectTimes = media.Where(client => client.Connected).Select(client => client.ConnectMs).OrderBy(value => value).ToList();

                // Держим SignalR живым весь измеряемый интервал: LiveKitPolicyReconciler
                // сверяет участников LiveKit с присутствием в звонке.
                Console.WriteLine($"Медиаклиенты подключены: {media.Count(client => client.Connected)}/{options.Participants}; " +
                                  $"установление связи p50/p95/max: {Percentile(connectTimes, 0.50):0}/{Percentile(connectTimes, 0.95):0}/{(connectTimes.Count > 0 ? connectTimes[^1] : 0):0} мс (порог 5 c).");
                var watchStarted = mediaWatch.Elapsed;
                while (mediaWatch.Elapsed - watchStarted < TimeSpan.FromSeconds(options.Duration) &&
                       !cancellation.IsCancellationRequested)
                    await Task.Delay(500, cancellation);
                foreach (var client in media.Where(client => !client.Finished))
                {
                    if (client.Process.HasExited)
                        continue;
                    client.Process.Kill(entireProcessTree: true);
                }
                await Task.WhenAll(media.Select(client => client.Process.WaitForExitAsync()
                    .WaitAsync(TimeSpan.FromSeconds(15), CancellationToken.None)));

                // ---------- 5. Итоги медиаэтапа ----------
                Console.WriteLine();
                Console.WriteLine(new string('=', 78));
                Console.WriteLine("MediaLoad: ИТОГИ ИСПЫТАНИЯ МЕДИАСВЯЗИ");
                Console.WriteLine(new string('=', 78));
                var connectedCount = media.Count(client => client.Connected);
                var publishedCameras = media.Count(client => client.Role == "camera" && client.Published >= 2);
                var publishedScreen = media.Count(client => client.Role == "screen" && client.Published >= 1);
                var listeners = media.Where(client => client.Role == "listener").ToList();
                var subscribedListeners = listeners.Count(client => client.Subscribed > 0);
                var framesListeners = listeners.Count(client => client.VideoFrames > 0 || client.AudioFrames > 0);
                Console.WriteLine($"Подключено медиаклиентов:                {connectedCount}/{options.Participants}");
                Console.WriteLine($"Опубликованы дорожки камер (640x360@15): {publishedCameras}/{options.Cameras} (камера+звук)");
                Console.WriteLine($"Опубликована демонстрация (1280x720@5): {publishedScreen}/{options.Screens}");
                Console.WriteLine($"Слушатели с подписками:                 {subscribedListeners}/{listeners.Count}");
                Console.WriteLine($"Слушатели с принятыми кадрами:          {framesListeners}/{listeners.Count} (получение медиаданных подтверждено кадрами)");
                Console.WriteLine($"Принято кадров видео/звука слушателями: {listeners.Sum(client => client.VideoFrames)}/{listeners.Sum(client => client.AudioFrames)}");
                var firstFrames = listeners.Select(client => client.FirstVideoFrameAt ?? client.FirstAudioFrameAt)
                    .Where(value => value is not null).Select(value => value!.Value).OrderBy(value => value).ToList();
                if (firstFrames.Count > 0)
                    Console.WriteLine($"Время до первого кадра у слушателей p50/max, мс: {Percentile(firstFrames, 0.50):0}/{firstFrames[^1]:0}");
                var p95Connect = Percentile(connectTimes, 0.95);
                Console.WriteLine($"Установление медиасвязи p50/p95/max, мс: {Percentile(connectTimes, 0.50):0}/{p95Connect:0}/{(connectTimes.Count > 0 ? connectTimes[^1] : 0):0} (порог 5 c)");
                var errors = media.Where(client => client.Error is not null).ToList();
                foreach (var client in errors)
                    Console.WriteLine($"Ошибка медиаклиента ({client.Role}): {client.Error}");
                Console.WriteLine("Задержка аудио (порог 300 мс) / видео и демонстрации (порог 1 c): NOT MEASURED —");
                Console.WriteLine("  этим инструментом сквозная задержка не измеряется: data channel в токенах Q.Sock");
                Console.WriteLine("  запрещён (CanPublishData=false); нужна отдельная методика с маркированными кадрами");
                Console.WriteLine("  и синхронизированными часами отправителя и получателя.");
                Console.WriteLine("Идентичности участников LiveKit сверены с выданными Q.Sock identity по JWT claims.");

                var passed = connectedCount == options.Participants
                    && publishedCameras == options.Cameras
                    && publishedScreen == options.Screens
                    && subscribedListeners == listeners.Count
                    && framesListeners == listeners.Count
                    && errors.Count == 0
                    && stillActive == options.Participants
                    && p95Connect <= 5000
                    && (!limitChecked || limitRejection is not null);
                Console.WriteLine(passed
                    ? $"ПРОЙДЕНО: {options.Participants} медиаподключений, публикация дорожек и получение данных подтверждены."
                    : "НЕ ПРОЙДЕНО: см. расхождения выше; недостающие подключения/данные не засчитаны.");
                return passed ? 0 : 6;
            }
            finally
            {
                foreach (var client in media)
                {
                    if (!client.Process.HasExited)
                        try { client.Process.Kill(entireProcessTree: true); }
                        catch (InvalidOperationException) { }
                    client.Process.Dispose();
                }
                try { await owner.Client.Post<CallInfo>($"api/calls/{callId}/end", null!, cancellation); }
                catch (Exception) { /* завершение звонка — лучшие усилия при сворачивании */ }
            }
        }
        finally
        {
            foreach (var user in users)
                await user.Client.DisposeAsync();
        }
    }

    /// <summary>Попытка JoinCall; HubException возвращается, успех — null.</summary>
    private static async Task<Exception?> TryJoinCallAsync(LoadUser user, Guid callId, CancellationToken cancellation)
    {
        try
        {
            await user.Client.Connection!.InvokeAsync<JsonElement>("JoinCall", callId, cancellation);
            return null;
        }
        catch (Microsoft.AspNetCore.SignalR.HubException exception)
        {
            return exception;
        }
        catch (Exception exception)
        {
            Console.WriteLine($"Неожиданная ошибка JoinCall: {exception.Message}");
            return exception;
        }
    }

    /// <summary>Медиатокен; null при недоступности медиасервера с диагностикой стенда.</summary>
    private static async Task<CallJoinInfo?> RequestMediaTokenAsync(MessengerClient client, Guid callId, CancellationToken cancellation)
    {
        try
        {
            return await client.Post<CallJoinInfo>($"api/calls/{callId}/media-token", null!, cancellation);
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            Console.WriteLine(
                "NOT RUN: медиатокен недоступен (HTTP 503) — сервер работает без настроенного LiveKit.\n" +
                "Задайте серверу LiveKit:Url, LiveKit:ApiKey и LiveKit:ApiSecret (см. Deployment/LiveKit-SFU.md)\n" +
                $"на выделенном тестовом стенде и повторите запуск. Причина: {exception.Message}");
            return null;
        }
    }

    private sealed record TokenClaims(string Identity, string? Room);

    /// <summary>
    /// Чтение identity и комнаты из claims JWT (без проверки подписи и без вывода токена).
    /// Токены .NET SDK LiveKit кладут identity в claims sub/jti, комната — в video.room.
    /// </summary>
    private static TokenClaims? DecodeTokenClaims(string token)
    {
        var parts = token.Split('.');
        if (parts.Length != 3)
            return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            switch (payload.Length % 4)
            {
                case 2: payload += "=="; break;
                case 3: payload += "="; break;
            }
            using var document = JsonDocument.Parse(Convert.FromBase64String(payload));
            var identity = document.RootElement.TryGetProperty("sub", out var subject) ? subject.GetString()
                : document.RootElement.TryGetProperty("jti", out var jti) ? jti.GetString()
                : document.RootElement.TryGetProperty("identity", out var id) ? id.GetString()
                : null;
            string? room = null;
            if (document.RootElement.TryGetProperty("video", out var video)
                && video.TryGetProperty("room", out var roomClaim))
                room = roomClaim.GetString();
            return identity is null ? null : new TokenClaims(identity, room);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static async Task<bool> CheckNodeAsync(Options options, CancellationToken cancellation)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = options.Node,
                ArgumentList = { "--version" },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            })!;
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15), cancellation);
            var version = (await process.StandardOutput.ReadToEndAsync(cancellation)).Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"node --version завершился с кодом {process.ExitCode}.");
            Console.WriteLine($"Node.js: {version} ({options.Node}).");
            return true;
        }
        catch (Exception error) when (error is not InvalidOperationException)
        {
            Console.WriteLine($"NOT RUN: Node.js не найден ({options.Node}): {error.Message}. " +
                "Установите Node.js (https://nodejs.org) или передайте --node <путь>.");
            return false;
        }
    }

    private static async Task<MediaClient> StartMediaClientAsync(Options options, string script, string url,
        string token, string role, string expectedIdentity, CancellationToken cancellation)
    {
        // Токен передаётся через stdin: он не должен попадать в списки процессов и журналы.
        var info = new ProcessStartInfo
        {
            FileName = options.Node,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(script);
        var process = Process.Start(info)!;
        var config = JsonSerializer.Serialize(new
        {
            url,
            token,
            role,
            width = role == "screen" ? 1280 : 640,
            height = role == "screen" ? 720 : 360,
            fps = role == "screen" ? 5 : 15,
            durationSec = options.Duration + 15,
        });
        await process.StandardInput.WriteAsync(config);
        await process.StandardInput.FlushAsync();
        process.StandardInput.Close();

        var media = new MediaClient { Process = process, Role = role, ExpectedIdentity = expectedIdentity };
        _ = PumpAsync(process.StandardOutput, line =>
        {
            if (!line.StartsWith("{\"event\""))
                return; // журналы SDK (pino) не являются протоколом испытания
            Console.WriteLine($"  [{role}] {line}");
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                switch (root.GetProperty("event").GetString())
                {
                    case "connected":
                        media.Connected = true;
                        media.ConnectMs = root.TryGetProperty("connectMs", out var ms) && ms.ValueKind == JsonValueKind.Number ? ms.GetDouble() : -1;
                        media.ConnectedIdentity = root.TryGetProperty("identity", out var identity) ? identity.GetString() : null;
                        media.ConnectedRoom = root.TryGetProperty("room", out var room) ? room.GetString() : null;
                        if (media.ConnectedIdentity != media.ExpectedIdentity)
                            media.Error = $"identity подключения ({media.ConnectedIdentity}) не совпадает с выданным Q.Sock ({media.ExpectedIdentity}).";
                        break;
                    case "published":
                        media.Published++;
                        break;
                    case "subscribed":
                        media.Subscribed++;
                        break;
                    case "firstVideoFrame":
                        if (media.FirstVideoFrameAt is null)
                            media.FirstVideoFrameAt = (DateTime.UtcNow - media.StartedUtc).TotalMilliseconds;
                        break;
                    case "firstAudioFrame":
                        if (media.FirstAudioFrameAt is null)
                            media.FirstAudioFrameAt = (DateTime.UtcNow - media.StartedUtc).TotalMilliseconds;
                        break;
                    case "stats":
                        if (root.TryGetProperty("videoFrames", out var video) && video.ValueKind == JsonValueKind.Number)
                            media.VideoFrames = video.GetInt64();
                        if (root.TryGetProperty("audioFrames", out var audio) && audio.ValueKind == JsonValueKind.Number)
                            media.AudioFrames = audio.GetInt64();
                        if (root.TryGetProperty("subscribed", out var subscribed) && subscribed.ValueKind == JsonValueKind.Number)
                            media.Subscribed = Math.Max(media.Subscribed, subscribed.GetInt32());
                        break;
                    case "error":
                        media.Error = root.TryGetProperty("message", out var message) ? message.GetString() : "неизвестная ошибка";
                        break;
                    case "finished":
                        media.Finished = true;
                        break;
                }
            }
            catch (JsonException) { }
        });
        _ = PumpAsync(process.StandardError, line =>
        {
            if (line.Length > 0 && media.Error is null && line.Contains("error", StringComparison.OrdinalIgnoreCase))
                media.Error = line.Length > 200 ? line[..200] : line;
        });
        return media;
    }

    private static async Task PumpAsync(StreamReader reader, Action<string> handle)
    {
        try
        {
            while (await reader.ReadLineAsync() is { } line)
                handle(line);
        }
        catch (ObjectDisposedException) { }
        catch (IOException) { }
    }

    private static async Task<bool> WaitForConnectedAsync(MediaClient client, TimeSpan timeout, CancellationToken cancellation)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !client.Connected && !client.Process.HasExited)
            await Task.Delay(200, cancellation);
        if (!client.Connected && !client.Process.HasExited)
        {
            client.Error ??= "таймаут подключения к медиасерверу";
            client.Process.Kill(entireProcessTree: true);
        }
        if (client.Process.HasExited && !client.Connected && client.Error is null)
            client.Error = $"медиаклиент завершился с кодом {client.Process.ExitCode} до подключения";
        return client.Connected;
    }

    private static double Percentile(List<double> samples, double part)
    {
        if (samples.Count == 0)
            return 0;
        var index = Math.Min(samples.Count - 1, Math.Max(0, (int)Math.Ceiling(part * samples.Count) - 1));
        return samples[index];
    }

    // ---------------------------- Подготовка аккаунтов ----------------------------

    /// <summary>
    /// Подготовка тестовых аккаунтов с учётом лимита авторизации (30 запросов/мин с адреса).
    /// Дозаявка: сначала один владелец для ранней проверки SFU, затем остальные.
    /// </summary>
    private static async Task<List<UserAccount>> PrepareAccounts(
        Options options, int total, List<UserAccount> existing, CancellationToken cancellation)
    {
        if (options.Credentials is not null && File.Exists(options.Credentials))
        {
            var stored = JsonSerializer.Deserialize<List<UserAccount>>(
                await File.ReadAllTextAsync(options.Credentials, cancellation), JsonOptions) ?? [];
            if (stored.Count >= total)
            {
                Console.WriteLine($"Переиспользуются подготовленные тестовые аккаунты: {options.Credentials}");
                return stored.Take(total).ToList();
            }
        }
        var accounts = new List<UserAccount>(existing);
        using var http = new HttpClient
        {
            BaseAddress = MessengerClient.NormalizeServer(options.Url),
            Timeout = TimeSpan.FromSeconds(20),
        };
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(options.PrepDeadlineMinutes);
        var watch = Stopwatch.StartNew();
        while (accounts.Count < total)
        {
            var account = new UserAccount(
                "media-load-" + Guid.NewGuid().ToString("N")[..8],
                "Load-Password-" + Guid.NewGuid().ToString("N")[..6],
                Guid.NewGuid().ToString(),
                "MediaLoad generator");
            await RegisterWithRetryAsync(http, account, deadline, cancellation);
            accounts.Add(account);
            if ((accounts.Count) % 5 == 0 || accounts.Count == total)
                Console.WriteLine($"Зарегистрировано аккаунтов: {accounts.Count}/{total} ({watch.Elapsed.TotalSeconds:0.0} c).");
        }
        if (options.Credentials is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.Credentials))!);
            await File.WriteAllTextAsync(options.Credentials, JsonSerializer.Serialize(accounts,
                new JsonSerializerOptions { WriteIndented = true }), cancellation);
        }
        return accounts;
    }

    private static async Task<LoadUser> LoginAsync(string server, UserAccount account, CancellationToken cancellation)
    {
        var client = new MessengerClient(server);
        try
        {
            var auth = await LoginWithRetryAsync(client, account, cancellation);
            client.Restore(auth);
            return new LoadUser(client, await client.Get<Profile>("api/me", cancellation), auth.SessionId);
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private static async Task<AuthResponse> RegisterWithRetryAsync(HttpClient http, UserAccount account, DateTime deadline, CancellationToken cancellation)
    {
        var body = JsonSerializer.Serialize(new
        {
            userName = account.UserName,
            password = account.Password,
            deviceId = account.DeviceId,
            deviceName = account.DeviceName,
        });
        for (var attempt = 1; ; attempt++)
        {
            if (DateTime.UtcNow > deadline)
                throw new InvalidOperationException(
                    $"Регистрация {account.UserName} не удалась: дедлайн подготовки истёк после {attempt - 1} попыток. " +
                    "Сервер ограничивает авторизацию 30 запросами/мин с адреса; увеличьте --prep-deadline-minutes " +
                    "или используйте --credentials с подготовленными аккаунтами.");
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await http.PostAsync("api/auth/register", content, cancellation);
            if (response.IsSuccessStatusCode)
                return (await response.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken: cancellation))!;
            if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            {
                var wait = RetryAfterSeconds(response) ?? 61;
                Console.WriteLine($"Лимит авторизации (HTTP {(int)response.StatusCode}): попытка {attempt}, " +
                                  $"ждём {wait} c; до дедлайна {(deadline - DateTime.UtcNow).TotalSeconds:0} c.");
                await Task.Delay(TimeSpan.FromSeconds(wait), cancellation);
                continue;
            }
            var details = await response.Content.ReadAsStringAsync(cancellation);
            throw new HttpRequestException(
                $"Регистрация {account.UserName} отклонена: HTTP {(int)response.StatusCode}; {Trim(details)}");
        }
    }

    private static async Task<AuthResponse> LoginWithRetryAsync(MessengerClient client, UserAccount account, CancellationToken cancellation)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await client.Login(account.UserName, account.Password, account.DeviceId,
                    account.DeviceName, register: false, cancellation);
            }
            catch (HttpRequestException exception) when (
                exception.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests
                && attempt < 20)
            {
                Console.WriteLine($"Лимит авторизации (HTTP {(int)exception.StatusCode!}): попытка {attempt}, ждём 61 c.");
                await Task.Delay(TimeSpan.FromSeconds(61), cancellation);
            }
        }
    }

    private static int? RetryAfterSeconds(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null)
            return null;
        if (header.Delta is { } delta)
            return (int)Math.Ceiling(delta.TotalSeconds);
        if (header.Date is { } date)
            return (int)Math.Ceiling((date - DateTime.UtcNow).TotalSeconds);
        return null;
    }

    private static string Trim(string text) => text.Length > 200 ? text[..200] + "…" : text;

    // ---------------------------- Параметры ----------------------------

    private sealed record Options(
        string Url, int Participants, int Cameras, int Screens, double Duration,
        string Node, string? MediaScript, string? LiveKitUrl, string? Credentials,
        double PrepDeadlineMinutes, double ConnectTimeoutSeconds)
    {
        public static Options Parse(string[] arguments)
        {
            string url = Environment.GetEnvironmentVariable("QSOCK_TEST_URL") ?? "http://127.0.0.1:5210";
            int participants = 30, cameras = 4, screens = 1;
            double duration = 300, connectTimeout = 15, prepDeadline = 30;
            string node = Environment.GetEnvironmentVariable("QSOCK_TEST_NODE") ?? "node";
            string? script = null, liveKitUrl = null, credentials = null;
            for (var index = 0; index < arguments.Length; index++)
            {
                string value = index + 1 < arguments.Length
                    ? arguments[index + 1]
                    : throw new ArgumentException($"Не указано значение аргумента {arguments[index]}.");
                void Next() => index++;
                switch (arguments[index])
                {
                    case "--url": url = value; Next(); break;
                    case "--participants": participants = int.Parse(value); Next(); break;
                    case "--cameras": cameras = int.Parse(value); Next(); break;
                    case "--screens": screens = int.Parse(value); Next(); break;
                    case "--duration": duration = Parse(value); Next(); break;
                    case "--node": node = value; Next(); break;
                    case "--media-script": script = value; Next(); break;
                    case "--livekit-url": liveKitUrl = value; Next(); break;
                    case "--credentials": credentials = value; Next(); break;
                    case "--prep-deadline-minutes": prepDeadline = Parse(value); Next(); break;
                    case "--connect-timeout": connectTimeout = Parse(value); Next(); break;
                    default:
                        throw new ArgumentException($"Неизвестный аргумент: {arguments[index]}. Параметры: " +
                            "--url --participants --cameras --screens --duration --node --media-script " +
                            "--livekit-url --credentials --prep-deadline-minutes --connect-timeout");
                }
            }
            static double Parse(string text) =>
                double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (participants <= 0 || cameras < 0 || screens < 0 || duration <= 0 || connectTimeout <= 0 || prepDeadline <= 0)
                throw new ArgumentException("Число участников, камер, длительность и таймауты должны быть положительными.");
            if (cameras + screens >= participants)
                throw new ArgumentException("Камеры и демонстрации должны оставлять минимум одного слушателя.");
            Uri? liveKitAddress = null;
            if (liveKitUrl is not null && !Uri.TryCreate(liveKitUrl, UriKind.Absolute, out liveKitAddress))
                throw new ArgumentException($"--livekit-url не является корректным адресом: {liveKitUrl}");
            if (liveKitAddress is { } && liveKitAddress.Scheme is not ("ws" or "wss" or "http" or "https"))
                throw new ArgumentException($"--livekit-url должен быть ws/wss/http/https адресом: {liveKitUrl}");
            credentials ??= Path.Combine(RepoRoot, "artifacts", "verification", "media-load-users.json");
            return new Options(url, participants, cameras, screens, duration, node, script, liveKitUrl, credentials,
                prepDeadline, connectTimeout);
        }

        public static string RepoRoot { get; } = FindRepoRoot();

        private static string FindRepoRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Q.Sock.slnx")))
                directory = directory.Parent;
            return directory?.FullName ?? ".";
        }
    }
}
