using System.IO.Compression;

namespace Q.Sock.Shared;

public static class Resources
{
    public static (Stream? Stream, bool IsCompressed) Open(
        string path,
        bool allowCompressed = false)
    {
        var name = "Q.Sock.Shared.Resources." +
            path.Replace('/', '.').Replace('\\', '.');

        var assembly = typeof(Resources).Assembly;
        var compressed = assembly.GetManifestResourceStream(name + ".br");

        if (compressed is not null)
        {
            if (allowCompressed)
                return (compressed, true);

            return (new BrotliStream(
                compressed, CompressionMode.Decompress), false);
        }

        return (assembly.GetManifestResourceStream(name), false);
    }
}