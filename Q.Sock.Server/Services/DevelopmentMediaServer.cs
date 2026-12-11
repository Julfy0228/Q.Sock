using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Q.Sock.Server.Services;

// Starts an isolated loopback SFU for a development launch with no external endpoint.
internal sealed class DevelopmentMediaServer(IConfiguration config, ILogger<DevelopmentMediaServer> log) : IHostedService, IDisposable
{
    private Process? process;
    private Microsoft.Win32.SafeHandles.SafeFileHandle? job;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var exe = config["LiveKit:DevelopmentExecutable"] ?? Path.Combine(AppContext.BaseDirectory, "livekit-server.exe");
        if (!File.Exists(exe)) exe = Path.Combine(AppContext.BaseDirectory, "tools", "livekit-server.exe");
        if (!File.Exists(exe))
            exe = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(dir => Path.Combine(dir, OperatingSystem.IsWindows() ? "livekit-server.exe" : "livekit-server"))
                .FirstOrDefault(File.Exists);
        if (exe is null)
        {
            log.LogWarning("Local LiveKit executable was not found at {Path}. Configure LiveKit:Url to use an external SFU.", exe);
            return;
        }
        var key = config["LiveKit:ApiKey"] ?? "qsock-local";
        var secret = config["LiveKit:ApiSecret"];
        if (secret == null || Encoding.UTF8.GetByteCount(secret) < 32)
            secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        // Separate ports allow concurrent debug instances without attaching to another SFU.
        using var apiPort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        using var rtcPort = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        using var udpPort = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
        apiPort.Start(); rtcPort.Start();
        int port = ((System.Net.IPEndPoint)apiPort.LocalEndpoint).Port;
        int tcp = ((System.Net.IPEndPoint)rtcPort.LocalEndpoint).Port;
        int udp = ((System.Net.IPEndPoint)udpPort.Client.LocalEndPoint!).Port;
        var settings = JsonSerializer.Serialize(new {
            port, bind_addresses = new[] { "127.0.0.1" },
            keys = new Dictionary<string, string> { [key] = secret },
            rtc = new { tcp_port = tcp, udp_port = udp, enable_loopback_candidate = true,
                node_ip = "127.0.0.1", ips = new { includes = new[] { "127.0.0.1/32" } } },
        });
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        start.Environment["LIVEKIT_CONFIG"] = settings;
        apiPort.Stop(); rtcPort.Stop(); udpPort.Close();
        process = Process.Start(start) ?? throw new InvalidOperationException("Не удалось запустить LiveKit.");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                try { job = WindowsChildJob.Attach(process); }
                catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 5)
                {
                    log.LogInformation("The debugger denied a nested job. The host will stop LiveKit during shutdown.");
                }
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (true)
            {
                if (process.HasExited) throw new InvalidOperationException("Локальный LiveKit завершился при запуске.");
                using var socket = new System.Net.Sockets.TcpClient();
                try { await socket.ConnectAsync("127.0.0.1", port, timeout.Token); break; }
                catch (System.Net.Sockets.SocketException) { await Task.Delay(100, timeout.Token); }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Dispose();
            log.LogWarning(ex, "Local LiveKit did not start on port {Port}.", port);
            return;
        }
        config["LiveKit:Url"] = $"ws://127.0.0.1:{port}";
        config["LiveKit:ApiKey"] = key;
        config["LiveKit:ApiSecret"] = secret;
    }

    public Task StopAsync(CancellationToken cancellationToken) { Dispose(); return Task.CompletedTask; }
    public void Dispose()
    {
        if (process is null) return;
        if (!process.HasExited) process.Kill();
        job?.Dispose();
        process.Dispose();
        process = null;
    }
}
