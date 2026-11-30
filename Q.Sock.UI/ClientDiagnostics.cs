using System.Diagnostics;
using System.Net;
using Avalonia.Threading;

namespace Q.Sock.UI;

public static class ClientDiagnostics
{
    private static readonly object Gate = new();
    private static string? file;
    private static Action<string>? platformLog;
    private static bool initialized;

    public static void Initialize(string? directory = null, Action<string>? log = null)
    {
        if (initialized)
            return;
        initialized = true;
        file = directory is null ? null : Path.Combine(directory, "client-errors.log");
        platformLog = log;
        Dispatcher.UIThread.UnhandledException += (_, error) =>
        {
            Record("UI dispatcher", error.Exception);
            // These represent cancelled or failed HTTP requests, without an unhandled state mutation.
            error.Handled = error.Exception is OperationCanceledException or HttpRequestException or WebException;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, error) =>
        {
            if (error.ExceptionObject is Exception exception)
                Record("Process", exception);
        };
        TaskScheduler.UnobservedTaskException += (_, error) =>
        {
            Record("Background task", error.Exception);
            error.SetObserved();
        };
    }

    public static void Record(string operation, Exception error)
    {
        try
        {
            var text = $"{DateTimeOffset.UtcNow:O} {operation}{Environment.NewLine}{Format(error)}{Environment.NewLine}";
            lock (Gate)
            {
                if (file is { } path)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    if (new FileInfo(path) is { Exists: true, Length: > 512 * 1024 })
                        File.Move(path, path + ".previous", overwrite: true);
                    File.AppendAllText(path, text);
                }
            }
            if (platformLog is { } log)
                log(text);
            else
                Trace.TraceError(text);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Trace.TraceError("{0}: {1}", operation, error.GetType().FullName);
        }
    }

    private static string Format(Exception error)
    {
        var stack = new StackTrace(error, false);
        var frames = stack.GetFrames().Select(frame =>
        {
            var method = frame.GetMethod();
            return $"  at {method?.DeclaringType?.FullName}.{method?.Name}";
        });
        var result = error.GetType().FullName + Environment.NewLine + string.Join(Environment.NewLine, frames);
        return error.InnerException is { } inner ? result + Environment.NewLine + Format(inner) : result;
    }
}
