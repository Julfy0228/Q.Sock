namespace Q.Sock.Shared.Plugins;

public interface IPluginFiles
{
    Task Store(string module, string sha256, Stream content, CancellationToken token);
    Task CopyTo(string module, string sha256, Stream destination, CancellationToken token);
}
