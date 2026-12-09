using System.Text.Json;
using Android.Content;
using Org.Qsock.Rtc;

namespace Q.Sock.Android;

internal sealed partial class AndroidCallSession
{
    private SfuRtc? liveKit;
    private bool useLiveKit;
    private readonly Dictionary<string, TaskCompletionSource<bool>> mediaOperations = [];

    private async Task ConnectLiveKit(Guid id)
    {
        var activity = MainActivity.Active ?? throw new InvalidOperationException("Приложение свернуто.");
        var credentials = await client.Post<JsonElement>($"api/calls/{id}/media-token");
        if (disposed || callId != id) return;
        liveKit?.Close();
        liveKit?.Dispose();
        liveKit = new SfuRtc(activity);
        var rtc = liveKit;
        signals.Start();
        await LiveKitOperation("join", () => rtc.Join(credentials.GetProperty("url").GetString()!,
            credentials.GetProperty("token").GetString()!));
    }

    private static bool IsLiveKit(JsonElement ice) =>
        ice.TryGetProperty("transport", out var transport) && transport.GetString() == "livekit";

    private Task SetLiveKitMicrophone(bool enabled) =>
        LiveKitOperation("microphone", () => liveKit!.Microphone(enabled));

    private Task SetLiveKitCamera(bool enabled) =>
        LiveKitOperation("camera", () => liveKit!.Camera(enabled));

    private void RefreshLiveKitFrames()
    {
        if (liveKit is null) return;
        tiles.Update("", liveKit.TakeFrame(null, false), liveKit.TakeFrame(null, true));
        Guid? currentSpeaker = null;
        foreach (var (id, person) in peers)
        {
            tiles.Update(id, liveKit.TakeFrame(id, false), liveKit.TakeFrame(id, true));
            var speaking = liveKit.Speaking(id);
            tiles.SetSpeaking(id, speaking);
            if (speaking) currentSpeaker ??= person;
        }
        var selfSpeaking = mic && liveKit.LocalSpeaking();
        tiles.SetSpeaking("", selfSpeaking);
        if (selfSpeaking) currentSpeaker ??= ownUserId;
        if (speaker != currentSpeaker) { speaker = currentSpeaker; Publish(); }
    }

    private async Task LiveKitOperation(string name, Action start)
    {
        if (mediaOperations.ContainsKey(name)) throw new InvalidOperationException("Операция уже выполняется.");
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        mediaOperations.Add(name, pending);
        try
        {
            start();
            if (!await pending.Task.WaitAsync(TimeSpan.FromSeconds(30)))
                throw new InvalidOperationException("Не удалось изменить состояние медиапотока.");
        }
        finally { mediaOperations.Remove(name); }
    }

    private void PollLiveKit()
    {
        if (liveKit is null) return;
        while (liveKit.Poll() is { } packet)
        {
            using var json = JsonDocument.Parse(packet);
            var root = json.RootElement;
            var kind = root.GetProperty("type").GetString();
            var data = root.GetProperty("data");
            switch (kind)
            {
                case "operation":
                    if (mediaOperations.TryGetValue(data.GetProperty("operation").GetString()!, out var task))
                        task.TrySetResult(data.GetProperty("success").GetBoolean());
                    break;
                case "participants":
                    var current = new HashSet<string>();
                    foreach (var value in data.GetProperty("identities").EnumerateArray())
                    {
                        var identity = value.GetString();
                        if (identity is null || identity.Length != 65 || identity[32] != ':'
                            || !Guid.TryParseExact(identity[..32], "N", out var userId)) continue;
                        current.Add(identity);
                        AddPeer(identity, userId, offer: false);
                    }
                    foreach (var identity in peers.Keys.Where(key => !current.Contains(key)).ToArray())
                    {
                        peers.Remove(identity);
                        tiles.Remove(identity);
                    }
                    Publish();
                    break;
                case "screen-ended": StopScreen(); break;
                case "reconnecting": notice("Восстанавливаем соединение…"); break;
                case "reconnected": notice(""); break;
                case "disconnected":
                    notice("Соединение с медиасервером потеряно.");
                    Disconnected();
                    break;
            }
        }
    }

    private void CloseLiveKit()
    {
        foreach (var operation in mediaOperations.Values) operation.TrySetCanceled();
        mediaOperations.Clear();
        liveKit?.Close();
        liveKit?.Dispose();
        liveKit = null;
    }
}
