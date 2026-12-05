using Avalonia.Controls;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.UI.Calls;

public interface ICallPlatform
{
    ICallSession Create(MessengerClient client, Action<string> notice);
}

public interface ICallSession : IAsyncDisposable
{
    Control View { get; }
    event Action<CallMediaState>? Changed;
    event Action<Guid, string, Guid?>? AvatarSelected;
    void ApplyTheme(MessengerTheme theme);
    Task Join(CallInfo call);
    Task ToggleMicrophone();
    Task ToggleCamera();
    Task ToggleScreen(ScreenShareOptions? options = null);
    Task SetMicrophoneOptions(MicrophoneOptions options);
    Task<MicrophoneDevice[]> GetMicrophones();
}

public sealed record ScreenShareOptions(int MaxSide = 720, int FramesPerSecond = 30,
    bool IncludeAudio = false, bool EntireDisplay = false);
public sealed record MicrophoneOptions(bool NoiseSuppression = true, string? DeviceId = null, bool EchoCancellation = true);
public sealed record MicrophoneDevice(string Id, string Name);

public sealed class CallMediaState
{
    public bool Connected { get; set; }
    public bool Microphone { get; set; }
    public bool Camera { get; set; }
    public bool Sharing { get; set; }
    public bool Expanded { get; set; }
    public Guid? SpeakerId { get; set; }
    public int Participants { get; set; }
}
