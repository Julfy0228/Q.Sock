using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;

namespace Q.Sock.Tests.Signaling;

/// <summary>
/// Стенд для интеграционных тестов сигналинга. Если задана переменная окружения
/// QSOCK_TEST_URL, используется внешний сервер; иначе изолированный экземпляр
/// Q.Sock.Server запускается автоматически во временной папке с отдельной БД.
/// </summary>
[SetUpFixture]
internal sealed class SignalingFixture
{
    private Process? server;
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

        var serverDll = Path.Combine(RepositoryRoot(), "Q.Sock.Server", "bin", "Debug", "net10.0", "Q.Sock.Server.dll");
        if (!File.Exists(serverDll))
            Assert.Fail(
                "Не найден Q.Sock.Server.dll. Соберите сервер перед запуском интеграционных тестов: "
                + "dotnet build Q.Sock.Server"
            );
        var appSettings = Path.Combine(RepositoryRoot(), "Q.Sock.Server", "appsettings.json");

        tempDirectory = Path.Combine(Path.GetTempPath(), "qsock-signaling-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var database = Path.Combine(tempDirectory, "chat.db");
        var state = Path.Combine(tempDirectory, "state");
        Directory.CreateDirectory(state);
        var plugins = Path.Combine(tempDirectory, "server-plugins");
        Directory.CreateDirectory(plugins);
        var modules = Path.Combine(tempDirectory, "client-modules");
        Directory.CreateDirectory(modules);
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
        start.Environment[$"ConnectionStrings__ChatDatabase"] = $"Data Source={database}";
        start.Environment["State__Directory"] = state;
        start.Environment["Logging__LogLevel__Default"] = "Error";
        start.Environment["Moodle__Enabled"] = "false";
        start.Environment["ServerPlugins__Directory"] = plugins;
        start.Environment["ClientPlugins__Directory"] = modules;

        server = Process.Start(start)!;
        try
        {
            await WaitForHealth(Address);
        }
        catch (Exception exception)
        {
            server.Kill();
            Assert.Fail(
                "Тестовый сервер Q.Sock.Server не поднялся за отведённое время. "
                + $"Журнал: {server.StandardOutput.ReadToEnd()}{server.StandardError.ReadToEnd()}. "
                + exception.Message
            );
        }
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        if (server is { } process)
        {
            process.Kill();
            process.WaitForExit(10000);
            process.Dispose();
        }
        try
        {
            if (tempDirectory.Length > 0)
                Directory.Delete(tempDirectory, recursive: true);
        }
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
