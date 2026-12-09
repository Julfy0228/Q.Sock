using System.Text.Json;
using Android.Content;
using Avalonia.Controls;
using Avalonia.Threading;
using Microsoft.AspNetCore.SignalR.Client;
using Org.Qsock.Rtc;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.UI;
using Q.Sock.UI.Calls;

namespace Q.Sock.Android;

internal sealed class AndroidCallPlatform : ICallPlatform
{
    public ICallSession Create(MessengerClient client, Action<string> notice) => new AndroidCallSession(client, notice);
}

internal sealed partial class AndroidCallSession : ICallSession
{
    private readonly MessengerClient client;
    private readonly HubConnection connection;
    private readonly Action<string> notice;
    private readonly DispatcherTimer signals = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly List<IDisposable> subscriptions = [];
    private readonly Dictionary<string, Guid> peers = [];
    private readonly Dictionary<Guid, MemberInfo> members = [];
    private readonly HashSet<string> negotiatedPeers = [];
    private readonly HashSet<string> pendingMedia = [];
    private readonly Guid projectionId = Guid.NewGuid();
    private readonly CallTiles tiles = new();
    private bool canSignalMedia;
    private ScreenShareOptions screenOptions = new();
    private MicrophoneOptions microphoneOptions = new();
    private Guid? speaker;
    private Guid ownUserId;
    private RtcPeer? rtc;
    private Guid? callId;
    private Task<JsonElement>? joining;
    private bool joined, disposed, sending, mic, camera, sharing, muted, canShare, requestingScreen;

    public AndroidCallSession(MessengerClient client, Action<string> notice)
    {
        this.client = client;
        this.notice = notice;
        connection = client.Connection ?? throw new InvalidOperationException("Нет соединения с сервером.");
        tiles.ExpansionChanged += Publish;
        signals.Tick += async (_, _) =>
        {
            if (useLiveKit) { PollLiveKit(); RefreshLiveKitFrames(); }
            else { RefreshFrames(); await SendSignals(); }
        };
    }

    public Control View => tiles;
    public event Action<CallMediaState>? Changed;
    public event Action<Guid, string, Guid?>? AvatarSelected;

    public async Task Join(CallInfo call)
    {
        var initialIce = client.Get<JsonElement>("api/calls/ice");
        var initialMembers = client.Get<MemberInfo[]>($"api/chats/{call.ChatId}/members");
        var initialProfile = client.Get<Profile>("api/me");
        await Task.WhenAll(initialIce, initialMembers, initialProfile);
        if (disposed) return;
        var ice = await initialIce;
        var profile = await initialProfile;
        ownUserId = profile.Id;
        canSignalMedia = ice.TryGetProperty("mediaState", out var mediaState) && mediaState.ValueKind == JsonValueKind.True;
        foreach (var member in await initialMembers)
            members[member.UserId] = member;

        var activity = MainActivity.Active ?? throw new InvalidOperationException("Приложение свернуто.");
        useLiveKit = IsLiveKit(ice);
        if (!useLiveKit) rtc = new RtcPeer(activity, ice.GetRawText());
        var localName = string.IsNullOrWhiteSpace(profile.DisplayName) ? profile.UserName : profile.DisplayName;
        tiles.Add("", localName, "Вы", profile.Id, profile.AvatarVersion, client);
        callId = call.Id;
        Listen("PeerJoined", payload =>
        {
            // LiveKit reports participants from the native SFU room. SignalR connection IDs
            // are not LiveKit identities and must never become participant tiles here.
            if (!useLiveKit) AddPeer(payload, offer: false);
        });
        Listen("PeerLeft", payload =>
        {
            if (useLiveKit) return;
            var id = payload.GetProperty("connectionId").GetString()!;
            if (peers.Remove(id))
            {
                if (!useLiveKit) rtc?.RemovePeer(id);
                tiles.Remove(id);
                negotiatedPeers.Remove(id);
                pendingMedia.Remove(id);
            }
            Publish();
        });
        Listen("RtcSignal", payload =>
        {
            if (useLiveKit) return;
            var id = payload.GetProperty("from").GetString()!;
            var type = payload.GetProperty("type").GetString();
            if (type != "media")
                AddPeer(id, payload.GetProperty("userId").GetGuid(), offer: false);
            rtc?.Signal(id, type, payload.GetProperty("data").GetRawText());
        });
        Listen("CallEnded", _ => Disconnected());
        Listen("CallModerated", ApplyModeration);
        connection.Reconnecting += Reconnecting;
        connection.Reconnected += Reconnected;
        connection.Closed += ConnectionClosed;
        ProjectionCaptureService.Ready += StartProjection;
        ProjectionCaptureService.Stopped += ProjectionStopped;
        joining = connection.InvokeAsync<JsonElement>("JoinCall", call.Id);
        var result = await joining;
        if (disposed || callId != call.Id) return;
        ApplyJoin(result);
        joined = true;
        if (useLiveKit) await ConnectLiveKit(call.Id);
        try { CallForegroundService.Start(activity); }
        catch (Java.Lang.IllegalStateException error) { ClientDiagnostics.Record("Android call service", error); }
        signals.Start();
        Publish();
    }

    private void Listen(string name, Action<JsonElement> action) =>
        subscriptions.Add(connection.On<JsonElement>(name, value => Dispatcher.UIThread.Post(() =>
        {
            if (disposed || callId is not { } id
                || !value.TryGetProperty("callId", out var call) || call.GetGuid() != id)
                return;
            try { action(value); }
            catch (Exception error) { Report(error); }
        })));

    private void AddPeer(JsonElement value, bool offer) =>
        AddPeer(value.GetProperty("connectionId").GetString()!, value.GetProperty("userId").GetGuid(), offer);

    private void AddPeer(string id, Guid userId, bool offer)
    {
        if (peers.ContainsKey(id)) return;
        rtc?.AddPeer(id, offer);
        peers.Add(id, userId);
        var member = members.GetValueOrDefault(userId);
        var name = member is null ? "Участник"
            : string.IsNullOrWhiteSpace(member.DisplayName) ? member.UserName : member.DisplayName;
        tiles.Add(id, name, name, userId, member?.AvatarVersion, client,
            (voice, screen) => { if (useLiveKit) liveKit?.AudioVolume(id, voice, screen); else rtc?.AudioVolume(id, voice, screen); },
            () => AvatarSelected?.Invoke(userId, name, member?.AvatarVersion));
        Publish();
    }

    private void RefreshFrames()
    {
        if (disposed || rtc is null) return;
        try
        {
            tiles.Update("", rtc.TakeFrame(null, false), rtc.TakeFrame(null, true));
            Guid? currentSpeaker = null;
            foreach (var (id, person) in peers)
            {
                tiles.Update(id, rtc.TakeFrame(id, false), rtc.TakeFrame(id, true));
                var speaking = rtc.Speaking(id);
                tiles.SetSpeaking(id, speaking);
                if (speaking) currentSpeaker ??= person;
            }
            var selfSpeaking = mic && rtc.LocalSpeaking();
            tiles.SetSpeaking("", selfSpeaking);
            if (selfSpeaking) currentSpeaker ??= ownUserId;
            if (speaker != currentSpeaker)
            {
                speaker = currentSpeaker;
                Publish();
            }
        }
        catch (Exception error) { Report(error); }
    }

    private async Task SendSignals()
    {
        if (sending || disposed || rtc is null || connection.State != HubConnectionState.Connected) return;
        sending = true;
        try
        {
            while (!disposed && rtc.Poll() is { } packet)
            {
                using var json = JsonDocument.Parse(packet);
                var signal = json.RootElement;
                var type = signal.GetProperty("type").GetString();
                if (type == "screen-ended")
                    StopScreen();
                else if (type == "error")
                    notice("Не удалось передать звук или видео. Проверьте подключение и TURN.");
                else if (signal.GetProperty("target").GetString() is { } target && peers.ContainsKey(target))
                {
                    await connection.InvokeAsync("Signal", target, type, signal.GetProperty("data").Clone());
                    if (canSignalMedia && type == "description" && peers.ContainsKey(target))
                    {
                        negotiatedPeers.Add(target);
                        pendingMedia.Add(target);
                    }
                }
            }
            foreach (var id in pendingMedia.ToArray())
            {
                if (disposed || !pendingMedia.Remove(id) || !peers.ContainsKey(id)) continue;
                await connection.InvokeAsync("Signal", id, "media", new { camera, screen = sharing });
            }
        }
        catch (Exception error) { if (!disposed) Report(error); }
        finally { sending = false; }
    }

    private void ApplyModeration(JsonElement payload)
    {
        switch (payload.GetProperty("action").GetString())
        {
            case "remove": Disconnected(); break;
            case "mute": muted = true; mic = false; rtc?.Microphone(false); CallForegroundService.UpdateCapture(false, camera); break;
            case "allow-mic": muted = false; break;
            case "deny-share": canShare = false; StopScreen(); break;
            case "allow-share": canShare = true; break;
        }
        Publish();
    }

    private Task Reconnecting(Exception? error)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (disposed) return;
            notice("Восстанавливаем соединение…");
            if (useLiveKit) return;
            signals.Stop();
            rtc?.ResetPeers();
            foreach (var id in peers.Keys) tiles.Remove(id);
            peers.Clear();
            negotiatedPeers.Clear();
            pendingMedia.Clear();
        });
        return Task.CompletedTask;
    }

    private Task ConnectionClosed(Exception? error)
    {
        Dispatcher.UIThread.Post(() => { if (!disposed) Disconnected(); });
        return Task.CompletedTask;
    }

    private async Task Reconnected(string? connectionId)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            if (disposed || callId is not { } id) return;
            try
            {
                var result = await connection.InvokeAsync<JsonElement>("JoinCall", id);
                if (disposed || callId != id) return;
                ApplyJoin(result);
                signals.Start();
                notice("");
                Publish();
            }
            catch (Exception error)
            {
                if (disposed || connection.State == HubConnectionState.Reconnecting) return;
                Report(error);
                Disconnected();
            }
        });
    }

    private void ApplyJoin(JsonElement result)
    {
        muted = result.GetProperty("muted").GetBoolean();
        canShare = result.GetProperty("canShare").GetBoolean();
        if (muted && mic) { mic = false; if (useLiveKit) _ = SetLiveKitMicrophone(false); else rtc?.Microphone(false); }
        if (!canShare && sharing) StopScreen();
        if (!useLiveKit)
            foreach (var peer in result.GetProperty("peers").EnumerateArray())
                AddPeer(peer, offer: true);
    }

    private void Disconnected()
    {
        signals.Stop();
        if (useLiveKit) CloseLiveKit();
        else
        {
            rtc?.Close();
            rtc?.Dispose();
            rtc = null;
        }
        callId = null;
        joined = false;
        Publish();
    }

    public async Task ToggleMicrophone()
    {
        if (!joined || (!useLiveKit && rtc is null)) return;
        if (muted)
        {
            notice("Микрофон ограничен модератором.");
            return;
        }
        if (!mic && (MainActivity.Active is not { } activity ||
            !await activity.RequestCallPermission(global::Android.Manifest.Permission.RecordAudio)))
        {
            notice("Разрешите доступ к микрофону.");
            return;
        }
        if (!joined || disposed || muted) return;
        if (useLiveKit) { liveKit?.NoiseSuppression(microphoneOptions.NoiseSuppression); await SetLiveKitMicrophone(!mic); }
        else { rtc!.NoiseSuppression(microphoneOptions.NoiseSuppression); rtc.Microphone(!mic); }
        mic = !mic;
        CallForegroundService.UpdateCapture(mic, camera);
        Publish();
    }

    public async Task ToggleCamera()
    {
        if (!joined || (!useLiveKit && rtc is null)) return;
        if (!camera && (MainActivity.Active is not { } activity ||
            !await activity.RequestCallPermission(global::Android.Manifest.Permission.Camera)))
        {
            notice("Разрешите доступ к камере.");
            return;
        }
        if (!joined || disposed) return;
        if (useLiveKit) await SetLiveKitCamera(!camera); else rtc!.Camera(!camera);
        camera = !camera;
        CallForegroundService.UpdateCapture(mic, camera);
        pendingMedia.UnionWith(negotiatedPeers);
        Publish();
    }

    public async Task ToggleScreen(ScreenShareOptions? options = null)
    {
        if (!joined || requestingScreen || MainActivity.Active is not { } activity) return;
        if (sharing)
        {
            if (options is null)
                StopScreen();
            else if (activity.Resources?.DisplayMetrics is { } display)
            {
                if (!useLiveKit) rtc?.ResizeScreen(display.WidthPixels, display.HeightPixels, options.MaxSide, options.FramesPerSecond);
                screenOptions = options;
            }
            return;
        }
        if (!canShare)
        {
            notice("Демонстрация экрана ограничена модератором.");
            return;
        }
        requestingScreen = true;
        try
        {
            if (options is not null) screenOptions = options;
            var permission = await activity.RequestCallProjection(screenOptions.EntireDisplay);
            if (permission is null || disposed || !joined || !canShare)
            {
                requestingScreen = false;
                return;
            }
            ProjectionCaptureService.Start(activity, permission, projectionId);
        }
        catch
        {
            requestingScreen = false;
            throw;
        }
    }

    public Task<MicrophoneDevice[]> GetMicrophones() => Task.FromResult<MicrophoneDevice[]>([]);

    public Task SetMicrophoneOptions(MicrophoneOptions options)
    {
        microphoneOptions = options;
        if (useLiveKit) liveKit?.NoiseSuppression(options.NoiseSuppression); else rtc?.NoiseSuppression(options.NoiseSuppression);
        return Task.CompletedTask;
    }

    private void StartProjection(Guid id, Intent permission)
    {
        if (id != projectionId || disposed || !requestingScreen || !joined || !canShare) return;
        requestingScreen = false;
        if ((!useLiveKit && rtc is null) || MainActivity.Active?.Resources?.DisplayMetrics is not { } metrics)
        {
            StopScreen();
            return;
        }
        try
        {
            var scale = Math.Min(1d, (double)screenOptions.MaxSide / Math.Max(metrics.WidthPixels, metrics.HeightPixels));
            if (useLiveKit) liveKit?.StartScreen(permission, Math.Max(2, (int)(metrics.WidthPixels * scale) & ~1), Math.Max(2, (int)(metrics.HeightPixels * scale) & ~1), screenOptions.FramesPerSecond);
            else rtc!.StartScreen(permission, Math.Max(2, (int)(metrics.WidthPixels * scale) & ~1), Math.Max(2, (int)(metrics.HeightPixels * scale) & ~1), screenOptions.FramesPerSecond);
            sharing = true;
            pendingMedia.UnionWith(negotiatedPeers);
            Publish();
        }
        catch (Exception error)
        {
            StopScreen();
            Report(error);
        }
    }

    private void ProjectionStopped(Guid id)
    {
        if (id != projectionId || disposed) return;
        requestingScreen = false;
        sharing = false;
        pendingMedia.UnionWith(negotiatedPeers);
        if (useLiveKit) liveKit?.StopScreen(); else rtc?.StopScreen();
        Publish();
    }

    private void StopScreen()
    {
        requestingScreen = false;
        sharing = false;
        pendingMedia.UnionWith(negotiatedPeers);
        if (useLiveKit) liveKit?.StopScreen(); else rtc?.StopScreen();
        ProjectionCaptureService.Stop(projectionId);
        Publish();
    }

    public void ApplyTheme(MessengerTheme value) { }

    private void Publish() => Changed?.Invoke(new()
    {
        Connected = joined, Microphone = mic, Camera = camera, Sharing = sharing,
        Expanded = tiles.IsExpanded,
        SpeakerId = speaker,
        Participants = joined ? peers.Values.Distinct().Count() + 1 : 0,
    });

    private void Report(Exception error)
    {
        ClientDiagnostics.Record("Android WebRTC", error);
        notice("Не удалось передать звук или видео.");
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        signals.Stop();
        foreach (var subscription in subscriptions) subscription.Dispose();
        connection.Reconnecting -= Reconnecting;
        connection.Reconnected -= Reconnected;
        connection.Closed -= ConnectionClosed;
        ProjectionCaptureService.Ready -= StartProjection;
        ProjectionCaptureService.Stopped -= ProjectionStopped;
        ProjectionCaptureService.Stop(projectionId);
        CallForegroundService.Stop();
        tiles.Clear();
        try { if (useLiveKit) CloseLiveKit(); else rtc?.Close(); }
        finally
        {
            rtc = null;
            if (callId is not null && connection.State == HubConnectionState.Connected)
            {
                try
                {
                    if (joining is not null) await joining;
                    if (connection.State == HubConnectionState.Connected)
                        await connection.InvokeAsync("LeaveCall");
                }
                catch (Exception error) { ClientDiagnostics.Record("Leave Android call", error); }
            }
        }
    }

}
