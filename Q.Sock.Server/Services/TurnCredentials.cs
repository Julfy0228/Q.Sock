using System.Security.Cryptography;
using System.Text;

namespace Q.Sock.Server.Services;

public static class TurnCredentials
{
    public static IceServerOptions? Create(IConfiguration configuration, Guid userId, DateTimeOffset now)
    {
        var urls = configuration.GetSection("WebRtc:Turn:Urls").Get<string[]>() ?? [];
        var secret = configuration["WebRtc:Turn:Secret"];
        if (string.IsNullOrEmpty(secret) || urls.Length == 0)
            return null;

        var username = $"{now.AddHours(12).ToUnixTimeSeconds()}:{userId:N}";
        var credential = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(secret),
            Encoding.UTF8.GetBytes(username)));
        return new() { Urls = urls, Username = username, Credential = credential };
    }
}

public sealed class IceServerOptions
{
    public string[] Urls { get; set; } = [];
    public string? Username { get; set; }
    public string? Credential { get; set; }
}
