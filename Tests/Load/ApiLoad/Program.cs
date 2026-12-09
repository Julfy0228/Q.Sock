using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Load.ApiLoad;

/// <summary>
/// Генератор текстовой нагрузки Q.Sock по ТЗ: N пользователей одновременно
/// подключены к SignalR, суммарный темп R сообщений/с; измеряются задержки
/// HTTP, доставки события получателю и первая порция истории. Подготовка
/// (регистрация/вход/подключение) измеряется отдельно и в темп не входит.
///
/// ГРАНИЦЫ ИЗМЕРЕНИЙ (не подменять понятиями):
///  - «Доставка» — время от подтверждения POST до события "Changed" у
///    подключённого получателя SignalR. Это НЕ время отображения в интерфейсе
///    (Avalonia): отрисовка отдельной проверкой с меткой времени после показа.
///  - p95 HTTP не является критерием ТЗ «доставка сообщения за 2 с».
///
/// Коды возврата: 0 — профиль достигнут без ошибок; 1 — ошибки выполнения
/// (запросы, подготовка, пустая выборка); 2 — профиль не достигнут.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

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
            return 1;
        }
        using var cancellation = new CancellationTokenSource();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            cancellation.Cancel();
            Console.WriteLine("Получен Ctrl+C: останавливаем нагрузку и фиксируем частичный итог.");
        };
        try
        {
            return RunLoad(options, cancellation.Token).GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            Console.WriteLine($"ОШИБКА ВЫПОЛНЕНИЯ ({error.GetType().Name}): {error.Message}");
            return 1;
        }
    }

    private static async Task<int> RunLoad(Options options, CancellationToken cancellation)
    {
        Console.WriteLine("ApiLoad Q.Sock — генератор текстовой нагрузки (SignalR + REST)");
        Console.WriteLine($"Сервер: {options.Url}");
        Console.WriteLine($"Профиль: {options.Users} пользователей, цель {options.Rate:0.##} сообщений/с, " +
                          $"длительность {options.Duration:0.##} c, допуск темпа {(options.RateTolerance * 100):0}%, " +
                          $"измерительных получателей: {options.Probes}.");

        var prepWatch = Stopwatch.StartNew();
        var accounts = await PrepareAccounts(options, cancellation);
        Console.WriteLine($"Учётные записи готовы: {accounts.Count} за {prepWatch.Elapsed.TotalSeconds:0.0} c.");

        var users = new List<LoadUser>();
        foreach (var account in accounts)
        {
            var client = new MessengerClient(options.Url);
            try
            {
                client.Restore(await LoginWithRetryAsync(client, account, cancellation));
                users.Add(new LoadUser(client, await client.Get<Profile>("api/me", cancellation)));
            }
            catch
            {
                await client.DisposeAsync();
                throw;
            }
        }
        var owner = users[0];
        var chat = await owner.Client.Post<JsonElement>("api/chats", new CreateChat
        {
            Name = "ApiLoad chat",
            Type = "group",
            UserIds = users.Skip(1).Select(user => user.Profile.Id).ToArray(),
        }, cancellation);
        var chatId = chat.GetProperty("id").GetGuid();
        var members = await owner.Client.Get<MemberRow[]>($"api/chats/{chatId}/members", cancellation);
        var memberIds = members.Select(member => member.UserId).ToHashSet();
        if (memberIds.Count != users.Count)
            throw new InvalidOperationException(
                $"Членство в чате неполное: {memberIds.Count} из {users.Count}. Нагрузка не запускается.");
        Console.WriteLine($"Аудитория готова: групповой чат, {memberIds.Count} участников (проверено по /members).");
        var prepSeconds = prepWatch.Elapsed.TotalSeconds;
        Console.WriteLine($"Время подготовки (вход, чат, членство): {prepSeconds:0.0} c — в измерение темпа не входит.");

        var connectWatch = Stopwatch.StartNew();
        var historySamples = new List<double>();
        var reconnects = 0L;
        foreach (var user in users)
        {
            user.Client.Reconnected += () => Interlocked.Increment(ref reconnects);
            await user.Client.Connect(cancellation);
            user.Client.Connection!.Closed += _ =>
            {
                user.Connected = false;
                return Task.CompletedTask;
            };
            user.Connected = true;
            var started = connectWatch.Elapsed.TotalSeconds;
            await user.Client.Get<ChatMessage[]>($"api/chats/{chatId}/messages?offset=0", cancellation);
            historySamples.Add(connectWatch.Elapsed.TotalSeconds - started);
        }
        var connectSeconds = connectWatch.Elapsed.TotalSeconds;
        Console.WriteLine($"Подключено SignalR-клиентов: {users.Count}/{options.Users}; " +
                          $"первая порция истории: {historySamples.Count} замеров (p95 {Percentile(historySamples, 0.95) * 1000:0} мс).");

        var loadWatch = Stopwatch.StartNew();
        var measurement = new Measurement(options, chatId, loadWatch);
        foreach (var user in users.Take(options.Probes))
            user.Client.Changed += change => measurement.RecordDelivery(change, user);

        long index = 0;
        while (!cancellation.IsCancellationRequested && index / options.Rate < options.Duration)
        {
            var target = index / options.Rate;
            var delay = target - loadWatch.Elapsed.TotalSeconds;
            if (delay > 0)
                await Task.Delay(TimeSpan.FromSeconds(delay), cancellation);
            if (Volatile.Read(ref measurement.InFlight) >= Math.Max(4, options.Users / 2))
            {
                measurement.Skipped();
                index++;
                continue;
            }
            measurement.ScheduleSend(users[(int)(index % users.Count)], index);
            index++;
        }
        await measurement.WaitRequestsFinished(TimeSpan.FromSeconds(options.RequestTimeoutSeconds * 2), cancellation);
        var scheduledEnd = loadWatch.Elapsed.TotalSeconds;
        measurement.WaitDrain(TimeSpan.FromSeconds(options.DeliveryThresholdSeconds + 5));
        var drainSeconds = loadWatch.Elapsed.TotalSeconds - scheduledEnd;
        // Снимок подключений/переподключений — до закрытия клиентов (закрытие меняет состояние).
        var connectedAtEnd = users.Count(user => user.Connected);
        var reconnectsAtEnd = reconnects;
        foreach (var user in users)
            await user.Client.DisposeAsync();

        var summary = measurement.BuildSummary(users, historySamples, prepSeconds,
            connectSeconds, scheduledEnd, drainSeconds,
            connectedAtEnd, reconnectsAtEnd);
        PrintSummary(summary, options);
        if (options.Output is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.Output))!);
            await File.WriteAllTextAsync(options.Output, JsonSerializer.Serialize(summary,
                new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }), cancellation);
            Console.WriteLine($"Полный отчёт (JSON, сырые выборки без секретов): {options.Output}");
        }
        return summary.Verdict.ExitCode;
    }

    // ---------------------------- Подготовка аккаунтов ----------------------------

    private static async Task<List<UserAccount>> PrepareAccounts(Options options, CancellationToken cancellation)
    {
        if (options.Credentials is not null && File.Exists(options.Credentials))
        {
            var stored = JsonSerializer.Deserialize<List<UserAccount>>(
                await File.ReadAllTextAsync(options.Credentials, cancellation), JsonOptions) ?? [];
            if (stored.Count >= options.Users)
            {
                Console.WriteLine($"Переиспользуются подготовленные тестовые аккаунты: {options.Credentials}");
                return stored.Take(options.Users).ToList();
            }
            Console.WriteLine($"Файл {options.Credentials} содержит {stored.Count} аккаунтов — меньше {options.Users}; готовим новые.");
        }
        using var http = new HttpClient
        {
            BaseAddress = MessengerClient.NormalizeServer(options.Url),
            Timeout = TimeSpan.FromSeconds(20),
        };
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(options.PrepDeadlineMinutes);
        var accounts = new List<UserAccount>();
        var registrationWatch = Stopwatch.StartNew();
        for (var index = 0; index < options.Users; index++)
        {
            var account = new UserAccount(
                "load-" + Guid.NewGuid().ToString("N")[..9],
                "Load-Password-" + Guid.NewGuid().ToString("N")[..6],
                Guid.NewGuid().ToString(),
                "ApiLoad generator");
            await RegisterWithRetryAsync(http, account, deadline, cancellation);
            accounts.Add(account);
            if ((index + 1) % 10 == 0 || index + 1 == options.Users)
                Console.WriteLine($"Зарегистрировано аккаунтов: {index + 1}/{options.Users} " +
                                  $"({registrationWatch.Elapsed.TotalSeconds:0.0} c от начала подготовки).");
        }
        if (options.Credentials is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.Credentials))!);
            await File.WriteAllTextAsync(options.Credentials, JsonSerializer.Serialize(accounts,
                new JsonSerializerOptions { WriteIndented = true }), cancellation);
            Console.WriteLine($"Учётные данные тестовых аккаунтов сохранены для повторного запуска: {options.Credentials}");
        }
        return accounts;
    }

    /// <summary>
    /// Регистрация с ограниченной обработкой лимита авторизации (политика сервера —
    /// 30 запросов/мин с адреса, HTTP 503; поддержан и 429). Учитывается Retry-After,
    /// если предоставлен. Лимитер не отключается; исчерпание дедлайна — понятная ошибка.
    /// </summary>
    private static async Task<AuthResponse> RegisterWithRetryAsync(
        HttpClient http, UserAccount account, DateTime deadline, CancellationToken cancellation)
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
                    "или передайте --credentials с подготовленными аккаунтами.");
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await http.PostAsync("api/auth/register", content, cancellation);
            if (response.IsSuccessStatusCode)
                return (await response.Content.ReadFromJsonAsync<AuthResponse>(cancellationToken: cancellation))!;
            if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests)
            {
                var wait = RetryAfterSeconds(response) ?? 61;
                Console.WriteLine($"Лимит авторизации (HTTP {(int)response.StatusCode}): попытка {attempt}, " +
                                  $"ждём {wait} c; до дедлайка {(deadline - DateTime.UtcNow).TotalSeconds:0} c.");
                await Task.Delay(TimeSpan.FromSeconds(wait), cancellation);
                continue;
            }
            var details = await response.Content.ReadAsStringAsync(cancellation);
            throw new HttpRequestException(
                $"Регистрация {account.UserName} отклонена: HTTP {(int)response.StatusCode}; {Trim(details)}");
        }
    }

    /// <summary>Вход (login) с той же обработкой лимита авторизации.</summary>
    private static async Task<AuthResponse> LoginWithRetryAsync(
        MessengerClient client, UserAccount account, CancellationToken cancellation)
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

    private static double? Percentile(IReadOnlyList<double> samples, double part)
    {
        if (samples.Count == 0)
            return null;
        var sorted = samples.OrderBy(value => value).ToArray();
        var index = Math.Min(sorted.Length - 1, Math.Max(0, (int)Math.Ceiling(part * sorted.Length) - 1));
        return sorted[index];
    }

    private static double? ToMs(double? seconds) => seconds is { } value ? Math.Round(value * 1000, 1) : null;

    // ---------------------------- Измерение ----------------------------

    private sealed class Measurement
    {
        private readonly Options options;
        private readonly Guid chatId;
        private readonly Stopwatch clock;
        private readonly ConcurrentDictionary<Guid, (double Sent, double Confirmed)> pending = new();
        private readonly ConcurrentDictionary<Guid, ConcurrentQueue<double>> earlyDeliveries = new();
        private readonly ConcurrentDictionary<Guid, int> deliveredProbes = new();
        private readonly object gate = new();
        private readonly List<double> httpLatencies = [];
        private readonly List<double> deliveryFromConfirm = [];
        private readonly List<double> deliveryFromSend = [];
        private long planned;
        private long confirmed;
        private long failed;
        private long timeouts;
        private long skipped;
        private long deliveredPairs;
        private long withinThresholdPairs;
        private double lastConfirmedAt;
        public long InFlight;

        public Measurement(Options options, Guid chatId, Stopwatch clock)
        {
            this.options = options;
            this.chatId = chatId;
            this.clock = clock;
        }

        public void ScheduleSend(LoadUser sender, long index)
        {
            Interlocked.Increment(ref planned);
            Interlocked.Increment(ref InFlight);
            _ = Task.Run(async () =>
            {
                var started = clock.Elapsed.TotalSeconds;
                try
                {
                    using var timeout = new CancellationTokenSource(
                        TimeSpan.FromSeconds(options.RequestTimeoutSeconds));
                    var response = await sender.Client.Post<JsonElement>(
                        $"api/chats/{chatId}/messages",
                        new SendMessageRequest
                        {
                            Text = "нагрузочное сообщение " + index,
                            ClientOperationId = Guid.NewGuid(),
                        }, timeout.Token);
                    var confirmedAt = clock.Elapsed.TotalSeconds;
                    var id = response.GetProperty("id").GetGuid();
                    pending[id] = (started, confirmedAt);
                    Interlocked.Increment(ref confirmed);
                    lock (gate)
                    {
                        httpLatencies.Add(confirmedAt - started);
                        lastConfirmedAt = confirmedAt;
                    }
                    // События у получателей могут опередить ответ HTTP отправителю (сервер
                    // рассылает сообщение внутри обработки POST): копим их и сопоставляем по id.
                    if (earlyDeliveries.TryGetValue(id, out var queued))
                    {
                        while (queued.TryDequeue(out var early))
                            RecordPair(id, early, (started, confirmedAt));
                    }
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref timeouts);
                    Interlocked.Increment(ref failed);
                }
                catch (Exception)
                {
                    Interlocked.Increment(ref failed);
                }
                finally
                {
                    Interlocked.Decrement(ref InFlight);
                }
            });
        }

        /// <summary>Событие Changed у измерительного получателя: фиксация доставки.</summary>
        public void RecordDelivery(JsonElement change, LoadUser receiver)
        {
            if (change.ValueKind != JsonValueKind.Object)
                return;
            if (!change.TryGetProperty("kind", out var kind) || kind.GetString() != "message")
                return;
            if (!change.TryGetProperty("chatId", out var chat) || chat.GetGuid() != chatId)
                return;
            if (!change.TryGetProperty("value", out var value)
                || !value.TryGetProperty("id", out var idProperty))
                return;
            var id = idProperty.GetGuid();
            if (pending.TryGetValue(id, out var started))
            {
                RecordPair(id, clock.Elapsed.TotalSeconds, started);
                receiver.DeliveryEvents++;
            }
            else if (earlyDeliveries.Count < 100000)
            {
                // Событие у получателя пришло раньше подтверждения HTTP отправителю.
                earlyDeliveries.GetOrAdd(id, _ => new ConcurrentQueue<double>())
                    .Enqueue(clock.Elapsed.TotalSeconds);
            }
        }

        /// <summary>Фиксация пары «сообщение — событие у получателя».</summary>
        private void RecordPair(Guid id, double eventTime, (double Sent, double Confirmed) started)
        {
            lock (gate)
            {
                // Отрицательное «от подтверждения» означает, что событие у получателя
                // опередило ответ отправителю; приводим к нулю, а не выбрасываем замер.
                deliveryFromConfirm.Add(Math.Max(0, eventTime - started.Confirmed));
                deliveryFromSend.Add(eventTime - started.Sent);
            }
            deliveredProbes.AddOrUpdate(id, 1, (_, count) => count + 1);
            Interlocked.Increment(ref deliveredPairs);
            if (eventTime - started.Sent <= options.DeliveryThresholdSeconds)
                Interlocked.Increment(ref withinThresholdPairs);
        }

        public void Skipped() => Interlocked.Increment(ref skipped);

        public async Task WaitRequestsFinished(TimeSpan limit, CancellationToken cancellation)
        {
            var deadline = DateTime.UtcNow + limit;
            while (Volatile.Read(ref InFlight) > 0 && DateTime.UtcNow < deadline)
                await Task.Delay(100, cancellation);
        }

        public void WaitDrain(TimeSpan limit)
        {
            var deadline = DateTime.UtcNow + limit;
            while (DateTime.UtcNow < deadline)
            {
                var expected = Interlocked.Read(ref confirmed) * Math.Max(1, options.Probes);
                if (Volatile.Read(ref deliveredPairs) >= expected)
                    break;
                Thread.Sleep(200);
            }
        }

        public Summary BuildSummary(List<LoadUser> users, List<double> history,
            double prepSeconds, double connectSeconds, double scheduledEnd, double drainSeconds,
            int connectedAtEnd, long reconnectsAtEnd)
        {
            double[] http, fromConfirm, fromSend, historySamples;
            double lastConfirmed;
            lock (gate)
            {
                http = httpLatencies.ToArray();
                fromConfirm = deliveryFromConfirm.ToArray();
                fromSend = deliveryFromSend.ToArray();
                historySamples = history.ToArray();
                lastConfirmed = lastConfirmedAt;
            }
            var connected = connectedAtEnd;
            var confirmedCount = Interlocked.Read(ref confirmed);
            var probes = Math.Max(1, options.Probes);
            var expectedPairs = confirmedCount * probes;
            var delivered = Interlocked.Read(ref deliveredPairs);
            var within = Interlocked.Read(ref withinThresholdPairs);
            var failedCount = Interlocked.Read(ref failed);
            // Окно измерения: от старта до последнего подтверждения (но не меньше конца расписания);
            // ожидание доставки (drain) в темп не входит.
            var measuredSeconds = Math.Max(scheduledEnd, lastConfirmed);
            var achieved = measuredSeconds > 0 ? confirmedCount / measuredSeconds : 0;
            var lostMessages = confirmedCount - deliveredProbes.Count;

            var problems = new List<string>();
            if (connected != options.Users)
                problems.Add($"подключено пользователей {connected}/{options.Users}");
            if (failedCount > 0)
                problems.Add($"ошибочных HTTP-запросов {failedCount} (таймаутов {Interlocked.Read(ref timeouts)})");
            if (confirmedCount == 0)
                problems.Add("пустая выборка: 0 подтверждённых сообщений — ошибка, а не PASS");
            if (achieved < options.Rate * (1 - options.RateTolerance))
                problems.Add($"фактический темп {achieved:0.00} сообщений/с ниже цели {options.Rate:0.##} " +
                             $"(допуск {options.RateTolerance * 100:0}%)");
            if (expectedPairs > 0 && (double)within / expectedPairs < 0.95)
                problems.Add($"доля доставок ≤ {options.DeliveryThresholdSeconds:0.#} c: " +
                             $"{100.0 * within / expectedPairs:0.0}% (минимум 95%)");
            if (historySamples.Length == 0 || (Percentile(historySamples, 0.95) ?? double.MaxValue)
                    > options.HistoryThresholdSeconds)
            {
                var p95 = ToMs(Percentile(historySamples, 0.95));
                problems.Add($"порог первой порции истории {options.HistoryThresholdSeconds:0.#} c " +
                             $"не выполнен (p95 {(p95 is { } value ? value.ToString("0") : "—")} мс)");
            }
            var exitCode = failedCount > 0 || confirmedCount == 0 || connected != options.Users ? 1
                : problems.Count > 0 ? 2
                : 0;

            return new Summary(
                Parameters: new Parameters(
                    Url: options.Url, Users: options.Users, Probes: probes,
                    TargetMessagesPerSecond: options.Rate, DurationSeconds: options.Duration,
                    RateTolerance: options.RateTolerance,
                    DeliveryThresholdSeconds: options.DeliveryThresholdSeconds,
                    HistoryThresholdSeconds: options.HistoryThresholdSeconds,
                    RequestTimeoutSeconds: options.RequestTimeoutSeconds),
                Measured: new Measured(
                    UsersConnected: connected, UsersTarget: options.Users,
                    PreparationSeconds: Math.Round(prepSeconds, 1),
                    ConnectSeconds: Math.Round(connectSeconds, 1),
                    MeasuredSeconds: Math.Round(measuredSeconds, 1),
                    DrainSeconds: Math.Round(drainSeconds, 1),
                    PlannedMessages: Interlocked.Read(ref planned),
                    ConfirmedMessages: confirmedCount,
                    FailedMessages: failedCount,
                    RequestTimeouts: Interlocked.Read(ref timeouts),
                    SkippedByBackpressure: Interlocked.Read(ref skipped),
                    DeliveredEvents: delivered,
                    ExpectedDeliveryEvents: expectedPairs,
                    DeliveredWithinThreshold: within,
                    DeliveredWithinThresholdRatio: Math.Round(expectedPairs == 0 ? 0 : (double)within / expectedPairs, 4),
                    LostMessages: lostMessages,
                    AchievedMessagesPerSecond: Math.Round(achieved, 3),
                    SignalRReconnects: reconnectsAtEnd),
                Http: new Latency(
                    ToMs(Percentile(http, 0.50)), ToMs(Percentile(http, 0.95)),
                    ToMs(Percentile(http, 0.99)),
                    http.Length > 0 ? Math.Round(http.Max() * 1000, 1) : (double?)null,
                    http.Length),
                Delivery: new DeliveryLatency(
                    ToMs(Percentile(fromConfirm, 0.50)), ToMs(Percentile(fromConfirm, 0.95)),
                    ToMs(Percentile(fromConfirm, 0.99)),
                    fromConfirm.Length > 0 ? Math.Round(fromConfirm.Max() * 1000, 1) : (double?)null,
                    ToMs(Percentile(fromSend, 0.50)), ToMs(Percentile(fromSend, 0.95)),
                    ToMs(Percentile(fromSend, 0.99)),
                    fromSend.Length > 0 ? Math.Round(fromSend.Max() * 1000, 1) : (double?)null,
                    fromConfirm.Length),
                History: new Latency(
                    ToMs(Percentile(historySamples, 0.50)), ToMs(Percentile(historySamples, 0.95)),
                    ToMs(Percentile(historySamples, 0.99)),
                    historySamples.Length > 0 ? Math.Round(historySamples.Max() * 1000, 1) : (double?)null,
                    historySamples.Length),
                Verdict: new Verdict(ExitCode: exitCode, Problems: problems.ToArray()),
                Raw: new RawSamples(
                    HttpLatencyMs: http.Select(value => Math.Round(value * 1000, 1)).ToArray(),
                    DeliveryFromConfirmMs: fromConfirm.Select(value => Math.Round(value * 1000, 1)).ToArray(),
                    DeliveryFromSendMs: fromSend.Select(value => Math.Round(value * 1000, 1)).ToArray(),
                    HistoryFirstPortionMs: historySamples.Select(value => Math.Round(value * 1000, 1)).ToArray()));
        }


    }

    private sealed record Summary(
        Parameters Parameters, Measured Measured, Latency Http,
        DeliveryLatency Delivery, Latency History,
        Verdict Verdict, RawSamples Raw);

    private sealed record MemberRow(Guid UserId);

    private sealed class LoadUser(MessengerClient client, Profile profile)
    {
        public MessengerClient Client { get; } = client;
        public Profile Profile { get; } = profile;
        public bool Connected { get; set; }
        public long DeliveryEvents { get; set; }
    }

    private sealed record UserAccount(string UserName, string Password, string DeviceId, string DeviceName);

    private static void PrintSummary(Summary summary, Options options)
    {
        var m = summary.Measured;
        Console.WriteLine();
        Console.WriteLine(new string('=', 78));
        Console.WriteLine("ApiLoad: ИТОГИ НАГРУЗОЧНОГО ИСПЫТАНИЯ");
        Console.WriteLine(new string('=', 78));
        Console.WriteLine($"Пользователи подключено/целевое:          {m.UsersConnected}/{m.UsersTarget}");
        Console.WriteLine($"Время подготовки (регистрация, чат):      {m.PreparationSeconds:0.0} c (в темп не входит)");
        Console.WriteLine($"Подключение SignalR и история:           {m.ConnectSeconds:0.0} c");
        Console.WriteLine($"Длительность измерения:                 {m.MeasuredSeconds:0.0} c (+ {m.DrainSeconds:0.0} c ожидание доставки)");
        Console.WriteLine($"Темп целевой/фактический, сообщений/с:  {options.Rate:0.##} / {m.AchievedMessagesPerSecond:0.00}");
        Console.WriteLine($"Запланировано/подтверждено/пропущено:    {m.PlannedMessages}/{m.ConfirmedMessages}/{m.SkippedByBackpressure}");
        Console.WriteLine($"Доставлено событий/ожидалось/потеряно сообщений: {m.DeliveredEvents}/{m.ExpectedDeliveryEvents}/{m.LostMessages}");
        Console.WriteLine($"Ошибки HTTP/таймауты:                    {m.FailedMessages}/{m.RequestTimeouts}");
        Console.WriteLine($"HTTP p50/p95/p99/max, мс:                {summary.Http.P50ms ?? -1}/{summary.Http.P95ms ?? -1}/{summary.Http.P99ms ?? -1}/{summary.Http.MaxMs ?? -1}");
        Console.WriteLine($"Доставка от отправки до события (головная метрика) p50/p95/p99/max, мс: {summary.Delivery.FromSendP50ms ?? -1}/{summary.Delivery.FromSendP95ms ?? -1}/{summary.Delivery.FromSendP99ms ?? -1}/{summary.Delivery.FromSendMaxMs ?? -1}");
        Console.WriteLine($"Доставка от подтверждения HTTP p50/p95/p99/max, мс: {summary.Delivery.FromConfirmP50ms ?? -1}/{summary.Delivery.FromConfirmP95ms ?? -1}/{summary.Delivery.FromConfirmP99ms ?? -1}/{summary.Delivery.FromConfirmMaxMs ?? -1}");
        Console.WriteLine($"Доля доставки ≤ {options.DeliveryThresholdSeconds:0.#} c:            {m.DeliveredWithinThresholdRatio * 100:0.0}% (минимум 95%)");
        Console.WriteLine($"Первая порция истории p50/p95/p99/max, мс: {summary.History.P50ms ?? -1}/{summary.History.P95ms ?? -1}/{summary.History.P99ms ?? -1}/{summary.History.MaxMs ?? -1}");
        Console.WriteLine("Примечание: задержка доставки — время события SignalR у получателя, а не отрисовки интерфейса.");
        if (summary.Verdict.Problems.Length == 0)
            Console.WriteLine("ПРОЙДЕНО: заданный профиль нагрузки достигнут без ошибок.");
        else
            foreach (var problem in summary.Verdict.Problems)
                Console.WriteLine($"НЕ ВЫПОЛНЕНО: {problem}");
        Console.WriteLine($"Код возврата: {summary.Verdict.ExitCode}");
    }

    // ---------------------------- Параметры ----------------------------

    private sealed record Options(
        string Url, int Users, double Rate, double Duration, int Probes, double RateTolerance,
        double DeliveryThresholdSeconds, double HistoryThresholdSeconds, double RequestTimeoutSeconds,
        double PrepDeadlineMinutes, string? Output, string? Credentials)
    {
        public static Options Parse(string[] arguments)
        {
            string url = "http://127.0.0.1:5210";
            int users = 50, probes = 5;
            double rate = 10, duration = 60, rateTolerance = 0.05;
            double deliveryThreshold = 2.0, historyThreshold = 3.0, requestTimeout = 10.0;
            double prepDeadline = 15;
            string? output = null, credentials = null;
            for (var index = 0; index < arguments.Length; index++)
            {
                string value = index + 1 < arguments.Length
                    ? arguments[index + 1]
                    : throw new ArgumentException($"Не указано значение аргумента {arguments[index]}.");
                switch (arguments[index])
                {
                    case "--url": url = value; index++; break;
                    case "--users": users = int.Parse(value); index++; break;
                    case "--rate": rate = Parse(value); index++; break;
                    case "--duration": duration = Parse(value); index++; break;
                    case "--probes": probes = int.Parse(value); index++; break;
                    case "--rate-tolerance": rateTolerance = Parse(value); index++; break;
                    case "--delivery-threshold": deliveryThreshold = Parse(value); index++; break;
                    case "--history-threshold": historyThreshold = Parse(value); index++; break;
                    case "--request-timeout": requestTimeout = Parse(value); index++; break;
                    case "--prep-deadline-minutes": prepDeadline = Parse(value); index++; break;
                    case "--output": output = value; index++; break;
                    case "--credentials": credentials = value; index++; break;
                    default:
                        throw new ArgumentException($"Неизвестный аргумент: {arguments[index]}. Параметры: " +
                            "--url --users --rate --duration --probes --rate-tolerance --delivery-threshold " +
                            "--history-threshold --request-timeout --prep-deadline-minutes --output --credentials");
                }
            }
            static double Parse(string text) =>
                double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
            if (users <= 0 || rate <= 0 || duration <= 0)
                throw new ArgumentException("Число пользователей, темп и длительность должны быть положительными.");
            if (probes <= 0 || probes > users)
                throw new ArgumentException("Число измерительных получателей (probes) должно быть в диапазоне 1..users.");
            if (rateTolerance is < 0 or >= 1 || deliveryThreshold <= 0 || historyThreshold <= 0
                || requestTimeout <= 0 || prepDeadline <= 0)
                throw new ArgumentException("Пороги, допуск темпа и таймауты должны быть положительными (допуск темпа меньше 1).");
            return new Options(url, users, rate, duration, probes, rateTolerance,
                deliveryThreshold, historyThreshold, requestTimeout, prepDeadline, output, credentials);
        }
    }
    private sealed record Parameters(
            string Url, int Users, int Probes, double TargetMessagesPerSecond,
            double DurationSeconds, double RateTolerance, double DeliveryThresholdSeconds,
            double HistoryThresholdSeconds, double RequestTimeoutSeconds);

    private sealed record Measured(
            int UsersConnected, int UsersTarget, double PreparationSeconds, double ConnectSeconds,
            double MeasuredSeconds, double DrainSeconds, long PlannedMessages, long ConfirmedMessages,
            long FailedMessages,
            long RequestTimeouts, long SkippedByBackpressure, long DeliveredEvents,
            long ExpectedDeliveryEvents, long DeliveredWithinThreshold, double DeliveredWithinThresholdRatio,
            long LostMessages, double AchievedMessagesPerSecond, long SignalRReconnects);

    private sealed record Latency(double? P50ms, double? P95ms, double? P99ms, double? MaxMs, int Samples);

    private sealed record DeliveryLatency(
            double? FromConfirmP50ms, double? FromConfirmP95ms, double? FromConfirmP99ms, double? FromConfirmMaxMs,
            double? FromSendP50ms, double? FromSendP95ms, double? FromSendP99ms, double? FromSendMaxMs,
            int Samples);

    private sealed record Verdict(int ExitCode, string[] Problems);

    private sealed record RawSamples(
            double[] HttpLatencyMs, double[] DeliveryFromConfirmMs, double[] DeliveryFromSendMs,
            double[] HistoryFirstPortionMs);
}
