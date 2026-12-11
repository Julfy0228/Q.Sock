using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.WebUtilities;
using Q.Sock.Shared;

namespace Q.Sock.Server.Providers;

public sealed class SharedFileVersionProvider(
    IFileVersionProvider fallback) : IFileVersionProvider
{
    private readonly Dictionary<string, string> _versions =
        new(StringComparer.OrdinalIgnoreCase);

    public void Register(string route, string path)
    {
        using var stream = Resources.Open(path).Stream
            ?? throw new FileNotFoundException(path);

        var hash = SHA256.HashData(stream);

        _versions[route] = WebEncoders.Base64UrlEncode(hash)[..10];
    }

    public string AddFileVersionToPath(
        PathString requestPathBase, string path)
    {
        var route = path.Split('?', '#')[0];

        if (route.StartsWith('/') && !route.StartsWith("//"))
        {
            if (requestPathBase.HasValue &&
                new PathString(route).StartsWithSegments(
                    requestPathBase, out var remaining))
            {
                route = remaining.Value ?? "";
            }

            if (_versions.TryGetValue(route, out var version))
                return QueryHelpers.AddQueryString(path, "v", version);
        }

        return fallback.AddFileVersionToPath(requestPathBase, path);
    }
}