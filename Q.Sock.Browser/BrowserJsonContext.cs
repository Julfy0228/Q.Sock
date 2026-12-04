using System.Text.Json;
using System.Text.Json.Serialization;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Calls;

namespace Q.Sock.Browser;

[JsonSerializable(typeof(List<BrowserAccount>))]
[JsonSerializable(typeof(BrowserRefreshResult))]
[JsonSerializable(typeof(Q.Sock.Shared.Models.Auth.LaunchResponse))]
[JsonSerializable(typeof(BrowserMediaJoin))]
[JsonSerializable(typeof(CallMediaState))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(ScreenShareOptions))]
[JsonSerializable(typeof(MicrophoneOptions))]
[JsonSerializable(typeof(MicrophoneDevice[]))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = true
)]
internal partial class BrowserJsonContext : JsonSerializerContext;

internal sealed class BrowserMediaJoin
{
    public required CallInfo Call { get; init; }
    public required JsonElement Ice { get; init; }
    public required string ConnectionId { get; init; }
    public required Dictionary<string, string> AvatarColors { get; init; }
    public required Dictionary<string, string> AvatarVersions { get; init; }
    public required string LocalUserId { get; init; }
    public required string LocalAvatarColor { get; init; }
    public required string LocalInitial { get; init; }
    public required Dictionary<string, string> Names { get; init; }
}
