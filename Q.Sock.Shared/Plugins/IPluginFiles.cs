namespace Q.Sock.Shared.Plugins;

public interface IPluginFiles
{
    Task<int> MaxUploadMbAsync() => throw new NotSupportedException();
    Task Store(string module, string sha256, Stream content, CancellationToken token);
    Task CopyTo(string module, string sha256, Stream destination, CancellationToken token);
    Task<Stream?> OpenRead(string module, string sha256, long size, CancellationToken token) =>
        Task.FromResult<Stream?>(null);
}

// Only marked GET endpoints may use a path-bound playback cookie.
public sealed record PluginMediaEndpoint;
