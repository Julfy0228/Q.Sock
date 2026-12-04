using System.Runtime.InteropServices;
using Avalonia.Controls;
using Q.Sock.UI;

namespace Q.Sock.Client;

internal sealed class WindowsMessageNotifications : IMessageNotifications, IDisposable
{
    private const uint CallbackMessage = 0x8001; // WM_APP + 1
    private const uint BalloonUserClick = 0x405;
    private const uint LeftButtonUp = 0x202;
    private const uint NoBalloonSound = 0x10;
    private const uint WaveFileAsync = 0x00020000 | 0x0001 | 0x0002 | 0x0010; // FILENAME, ASYNC, NODEFAULT, NOSTOP
    private const int AcceptsNotifications = 5;
    private readonly Window window;
    private (Guid ChatId, Guid SessionId, Guid? CallId)? lastNotification;
    public Func<Guid, Guid, Guid?, Task>? OpenChat { get; set; }

    private NotificationData data;
    private bool registered;
    private nint ownedIcon;

    public WindowsMessageNotifications(Window window)
    {
        this.window = window;
        data.Size = Marshal.SizeOf<NotificationData>();
        data.Id = 1;
        data.Tooltip = "Q.Sock";
        data.Title = "";
        data.Body = "";
        if (OperatingSystem.IsWindows())
            Win32Properties.AddWndProcHookCallback(window, HandleNotification);
    }

    private nint HandleNotification(nint windowHandle, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != CallbackMessage)
            return 0;
        if ((uint)lParam == LeftButtonUp && !window.IsVisible)
        {
            handled = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(Restore);
            return 0;
        }
        if ((uint)lParam != BalloonUserClick || lastNotification is not { } target || OpenChat is not { } open)
            return 0;
        handled = true;
        lastNotification = null;
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            Restore();
            await open(target.ChatId, target.SessionId, target.CallId);
        });
        return 0;
    }

    private void Restore()
    {
        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public void HideToTray()
    {
        if (Register())
            window.Hide();
    }

    private bool Register()
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle() is not { } handle)
            return false;
        if (registered)
            return true;
        data.Window = handle.Handle;
        if (ownedIcon == 0)
            ExtractIcon(Path.Combine(AppContext.BaseDirectory, "Q.Sock.Client.exe"), 0, 0, out ownedIcon, 1);
        data.Icon = ownedIcon != 0 ? ownedIcon : LoadIcon(0, 32512);
        data.CallbackMessage = CallbackMessage;
        data.Flags = 0x1 | 0x2 | 0x4;
        registered = Send(0, ref data);
        return registered;
    }

    public bool IsActive => window.IsActive || window.OwnedWindows.Any(owned => owned.IsActive);
    public Task<bool> Enable() => Task.FromResult(OperatingSystem.IsWindows());

    public void Show(string title, string body, Guid chatId, Guid sessionId, Guid? callId = null)
        => Display(title, body, chatId, sessionId, callId, message: false);

    public void ShowMessage(string title, string body, Guid chatId, Guid sessionId, Guid messageId)
        => Display(title, body, chatId, sessionId, null, message: true);

    private void Display(string title, string body, Guid chatId, Guid sessionId, Guid? callId, bool message)
    {
        if (!Register())
            return;
        data.Title = Limit(title, 63);
        data.Body = Limit(body, 255);
        data.Flags = 0x10;
        data.InfoFlags = message ? 1 | NoBalloonSound : 1;
        if (!Send(1, ref data))
            return;

        lastNotification = (chatId, sessionId, callId);
        if (message && SHQueryUserNotificationState(out var state) == 0 && state == AcceptsNotifications)
            PlaySound(Path.Combine(AppContext.BaseDirectory, "media", "message.wav"), 0, WaveFileAsync);
    }

    public void DismissCall(Guid callId)
    {
        if (!registered || lastNotification?.CallId != callId)
            return;
        lastNotification = null;
        if (window.IsVisible)
        {
            Send(2, ref data);
            registered = false;
        }
        else
        {
            data.Body = "";
            data.Flags = 0x10;
            Send(1, ref data);
        }
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
            Win32Properties.RemoveWndProcHookCallback(window, HandleNotification);
        if (registered)
            Send(2, ref data);
        registered = false;
        if (ownedIcon != 0)
        {
            DestroyIcon(ownedIcon);
            ownedIcon = 0;
        }
    }

    private static string Limit(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotificationData
    {
        public int Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tooltip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Body;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PlaySound(string fileName, nint module, uint flags);

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Send(uint command, ref NotificationData data);

    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIcon(string fileName, int index, nint largeIcon, out nint smallIcon, uint count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint icon);
}
