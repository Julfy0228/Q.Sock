using System.Globalization;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Avalonia.Browser;
using Avalonia.Controls;
using Avalonia.Platform;
using Microsoft.AspNetCore.SignalR.Client;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Calls;

namespace Q.Sock.Browser;

public sealed class BrowserCallPlatform : ICallPlatform
{
    public ICallSession Create(MessengerClient client, Action<string> notice) =>
        new BrowserCallSession(client, notice);
}

internal sealed class BrowserCallSession : ICallSession
{
    private readonly MessengerClient client;
    private readonly Action<string> notice;
    private readonly List<IDisposable> subscriptions = [];
    private readonly string id = Guid.NewGuid().ToString("N");
    private readonly TaskCompletionSource ready = new();
    private MessengerTheme theme = new();
    private bool disposed;

    public Control View { get; }
    public event Action<CallMediaState>? Changed;
    public event Action<Guid, string, Guid?>? AvatarSelected;

    public void OpenProfile(Guid userId, string name, Guid? version) => AvatarSelected?.Invoke(userId, name, version);

    public BrowserCallSession(MessengerClient client, Action<string> notice)
    {
        this.client = client;
        this.notice = notice;
        View = new BrowserVideoHost(id, () =>
        {
            UpdateTheme();
            ready.TrySetResult();
        });
        BrowserMediaExports.Sessions.Add(id, this);
        foreach (var eventName in new[] { "RtcSignal", "PeerLeft", "CallEnded", "CallModerated" })
        {
            var capturedName = eventName;
            subscriptions.Add(
                client.Connection!.On<JsonElement>(
                    capturedName,
                    payload =>
                    {
                        if (!disposed && ready.Task.IsCompletedSuccessfully)
                            BrowserMedia.Receive(id, capturedName, payload.GetRawText());
                    }
                )
            );
        }
        client.Connection!.Reconnecting += Reconnecting;
        client.Connection!.Reconnected += Reconnected;
        client.Connection!.Closed += Closed;
    }

    private Task Reconnecting(Exception? exception)
    {
        if (!disposed) notice("Восстанавливаем соединение…");
        return Task.CompletedTask;
    }

    private async Task Reconnected(string? connectionId)
    {
        if (disposed || !ready.Task.IsCompletedSuccessfully) return;
        try
        {
            await BrowserMedia.Command(id, "rejoin", JsonSerializer.Serialize(connectionId ?? "",
                BrowserJsonContext.Default.String));
            if (!disposed) notice("");
        }
        catch (Exception)
        {
            if (disposed || client.Connection!.State == HubConnectionState.Reconnecting) return;
            notice("Соединение с этим звонком не восстановилось.");
            await BrowserMedia.Command(id, "leave", "{}");
        }
    }

    private Task Closed(Exception? exception) => disposed || !ready.Task.IsCompletedSuccessfully
        ? Task.CompletedTask : BrowserMedia.Command(id, "leave", "{}");

    public async Task Join(CallInfo call)
    {
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var ice = await client.Get<JsonElement>("api/calls/ice");
        var members = await client.Get<MemberInfo[]>($"api/chats/{call.ChatId}/members");
        var profile = await client.Get<Profile>("api/me");
        var data = JsonSerializer.Serialize(
            new BrowserMediaJoin
            {
                Call = call,
                AvatarColors = members.ToDictionary(
                    member => member.UserId.ToString(),
                    member => Q.Sock.Core.AvatarColors.For(member.UserId, AvatarKind.User)
                ),
                AvatarVersions = members.Where(member => member.AvatarVersion.HasValue)
                    .ToDictionary(member => member.UserId.ToString(), member => member.AvatarVersion!.Value.ToString()),
                LocalUserId = profile.Id.ToString(),
                LocalAvatarColor = Q.Sock.Core.AvatarColors.For(profile.Id, AvatarKind.User),
                LocalInitial = StringInfo.GetNextTextElement(
                    string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.UserName : profile.DisplayName.Trim()
                ).ToUpperInvariant(),
                Ice = ice,
                ConnectionId = client.Connection!.ConnectionId!,
                Names = members.ToDictionary(
                    member => member.UserId.ToString(),
                    member =>
                        string.IsNullOrWhiteSpace(member.DisplayName)
                            ? member.UserName
                            : member.DisplayName
                ),
            },
            BrowserJsonContext.Default.BrowserMediaJoin
        );
        await BrowserMedia.Command(id, "join", data);
    }

    public Task ToggleMicrophone() => BrowserMedia.Command(id, "mic", "{}");

    public Task ToggleCamera() => BrowserMedia.Command(id, "camera", "{}");

    public Task ToggleScreen(ScreenShareOptions? options = null) =>
        BrowserMedia.Command(id, "share", options is null ? "null" :
            JsonSerializer.Serialize(options, BrowserJsonContext.Default.ScreenShareOptions));

    public Task SetMicrophoneOptions(MicrophoneOptions options) =>
        BrowserMedia.Command(id, "mic-options", JsonSerializer.Serialize(options, BrowserJsonContext.Default.MicrophoneOptions));

    public async Task<MicrophoneDevice[]> GetMicrophones() =>
        JsonSerializer.Deserialize(await BrowserMedia.Microphones(), BrowserJsonContext.Default.MicrophoneDeviceArray) ?? [];

    public void ApplyTheme(MessengerTheme theme)
    {
        this.theme = theme;
        if (!disposed && ready.Task.IsCompletedSuccessfully)
            UpdateTheme();
    }

    private void UpdateTheme() =>
        BrowserMedia.SetTheme(
            id,
            theme.Colors["background"],
            theme.Colors["panel"],
            theme.Colors["muted"],
            theme.Colors["text"]
        );

    internal void Update(string json) =>
        Changed?.Invoke(
            JsonSerializer.Deserialize(json, BrowserJsonContext.Default.CallMediaState)!
        );

    internal void Notice(string message) => notice(message);

    internal async Task<string> GetAvatar(string id, string version)
    {
        if (!Guid.TryParse(id, out var user) || !Guid.TryParse(version, out var revision))
            return "";
        try
        {
            return "data:image/png;base64," + Convert.ToBase64String(
                await client.Download($"api/avatars/{user}/{revision}")
            );
        }
        catch (HttpRequestException)
        {
            return "";
        }
    }

    internal async Task<string> Invoke(string method, string arguments)
    {
        var values = JsonSerializer.Deserialize(
            arguments,
            BrowserJsonContext.Default.JsonElementArray
        )!;
        if (method == "JoinCall")
        {
            var result = await client.Connection!.InvokeAsync<JsonElement>(
                method,
                values[0].GetGuid()
            );
            return result.GetRawText();
        }
        if (method == "MediaToken")
        {
            var result = await client.Post<JsonElement>($"api/calls/{values[0].GetGuid()}/media-token");
            return result.GetRawText();
        }
        if (method == "LeaveCall")
            await client.Connection!.InvokeAsync(method);
        else if (method == "Signal")
            await client.Connection!.InvokeAsync(
                method,
                values[0].GetString(),
                values[1].GetString(),
                values[2]
            );
        else
            throw new InvalidOperationException("Неизвестная команда медиамоста.");
        return "null";
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed)
            return;
        disposed = true;
        try
        {
            if (ready.Task.IsCompletedSuccessfully)
                await BrowserMedia.Command(id, "dispose", "{}");
        }
        finally
        {
            foreach (var subscription in subscriptions)
                subscription.Dispose();
            client.Connection!.Reconnecting -= Reconnecting;
            client.Connection!.Reconnected -= Reconnected;
            client.Connection!.Closed -= Closed;
            BrowserMediaExports.Sessions.Remove(id);
        }
    }
}

internal sealed class BrowserVideoHost(string id, Action ready) : NativeControlHost
{
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        var handle = new JSObjectControlHandle(BrowserMedia.CreateHost(id));
        ready();
        return handle;
    }
}

internal static partial class BrowserMedia
{
    [JSImport("media.createHost", "qsock")]
    public static partial JSObject CreateHost(string id);

    [JSImport("media.command", "qsock")]
    public static partial Task Command(string id, string command, string data);

    [JSImport("media.microphones", "qsock")]
    public static partial Task<string> Microphones();

    [JSImport("media.setTheme", "qsock")]
    public static partial void SetTheme(string id, string background, string panel, string muted, string text);

    [JSImport("media.receive", "qsock")]
    public static partial void Receive(string id, string name, string data);
}

public static partial class BrowserMediaExports
{
    internal static readonly Dictionary<string, BrowserCallSession> Sessions = [];

    [JSExport]
    public static Task<string> Invoke(string id, string method, string arguments) =>
        Sessions[id].Invoke(method, arguments);

    [JSExport]
    public static Task<string> GetAvatar(string sessionId, string id, string version) =>
        Sessions.TryGetValue(sessionId, out var session) ? session.GetAvatar(id, version) : Task.FromResult("");

    [JSExport]
    public static void Update(string id, string state)
    {
        if (Sessions.TryGetValue(id, out var session))
            session.Update(state);
    }

    [JSExport]
    public static void OpenProfile(string sessionId, string userId, string name, string version)
    {
        if (Sessions.TryGetValue(sessionId, out var session) && Guid.TryParse(userId, out var person))
            session.OpenProfile(person, name, Guid.TryParse(version, out var photo) ? photo : null);
    }

    [JSExport]
    public static void Notice(string id, string message)
    {
        if (Sessions.TryGetValue(id, out var session))
            session.Notice(message);
    }
}
