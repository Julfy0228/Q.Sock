using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;

namespace Q.Sock.Tests.Signaling;

/// <summary>
/// Стенд для интеграционных тестов сигналинга. Если задана переменная окружения
/// QSOCK_TEST_URL, используется внешний сервер; иначе изолированный экземпляр
/// Q.Sock.Server запускается автоматически во временной папке с отдельной БД.
/// Путь к серверу определяется по фактической конфигурации сборки тестов
/// (метаданные MSBuild) и может быть переопределён переменной QSOCK_SERVER_DLL.
/// </summary>
[SetUpFixture]
internal sealed class SignalingFixture
{
    private Process? server;
    private readonly StringBuilder output = new();
    private string tempDirectory = "";

    public static string Address { get; private set; } = "";

    [OneTimeSetUp]
    public async Task SetUp()
    {
        var external = Environment.GetEnvironmentVariable("QSOCK_TEST_URL");
        if (!string.IsNullOrWhiteSpace(external))
        {
            Address = external.TrimEnd('/') + "/";
            await WaitForHealth(Address);
            return;
        }

        var serverDll = TestBuildEnvironment.RequiredAssembly(
            Path.Combine("Q.Sock.Server"),
            "Q.Sock.Server.dll",
            "QSOCK_SERVER_DLL"
        );
        var appSettings = Path.Combine(RepositoryRoot(), "Q.Sock.Server", "appsettings.json");

        tempDirectory = Path.Combine(Path.GetTempPath(), "qsock-signaling-" + Guid.NewGuid().ToString("N"));
        var database = Path.Combine(tempDirectory, "chat.db");
        var state = Path.Combine(tempDirectory, "state");
        var plugins = Path.Combine(tempDirectory, "server-plugins");
        var modules = Path.Combine(tempDirectory, "client-modules");
        foreach (var directory in new[] { tempDirectory, state, plugins, modules })
            Directory.CreateDirectory(directory);
        File.Copy(appSettings, Path.Combine(tempDirectory, "appsettings.json"));

        var port = FreePort();
        Address = $"http://127.0.0.1:{port}/";
        var start = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("QSOCK_TEST_DOTNET") ?? "dotnet",
            Arguments = $"\"{serverDll}\" --urls http://127.0.0.1:{port} --contentRoot \"{tempDirectory}\" --InstanceConfiguration=",
            WorkingDirectory = tempDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        start.Environment["DOTNET_ENVIRONMENT"] = "Production";
        start.Environment["ConnectionStrings__ChatDatabase"] = $"Data Source={database}";
        start.Environment["State__Directory"] = state;
        start.Environment["Logging__LogLevel__Default"] = "Error";
        start.Environment["Moodle__Enabled"] = "false";
        start.Environment["ServerPlugins__Directory"] = plugins;
        start.Environment["ClientPlugins__Directory"] = modules;

        server = Process.Start(start)!;
        // stdout/stderr читаются асинхронно, чтобы не заполнить буфер канала вывода.
        _ = ReadTailAsync(server.StandardOutput);
        _ = ReadTailAsync(server.StandardError);
        try
        {
            await WaitForHealth(Address);
        }
        catch (Exception exception)
        {
            var tail = output.ToString();
            Assert.Fail(
                "Тестовый сервер Q.Sock.Server не поднялся за отведённое время. "
                + $"Хвост вывода: {tail}. {exception.Message}"
            );
        }
    }

    [OneTimeTearDown]
    public async Task TearDown()
    {
        if (server is { } process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                }
            }
            catch (InvalidOperationException) { }
            catch (TimeoutException)
            {
                process.Kill(entireProcessTree: true);
            }
            finally
            {
                process.Dispose();
            }
        }
        if (tempDirectory.Length > 0)
            for (var attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    Directory.Delete(tempDirectory, recursive: true);
                    break;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                await Task.Delay(300);
            }
    }

    /// <summary>Ограниченный буфер последних строк вывода для диагностики сбоев.</summary>
    private async Task ReadTailAsync(StreamReader reader)
    {
        var tail = new Queue<string>();
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                lock (output)
                {
                    tail.Enqueue(line);
                    while (tail.Count > 200)
                        tail.Dequeue();
                    output.Clear();
                    output.AppendJoin("\n", tail);
                }
            }
        }
        catch (ObjectDisposedException) { }
        catch (IOException) { }
    }

    private static async Task WaitForHealth(string address)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var response = await client.GetAsync(address + "health");
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) { }

            await Task.Delay(200);
        }
        Assert.Fail($"Сервер {address} недоступен; обязательное окружение для интеграционных тестов не готово.");
    }

    private static int FreePort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Q.Sock.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? ".";
    }
}
