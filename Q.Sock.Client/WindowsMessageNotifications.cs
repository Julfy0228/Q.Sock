using System.Runtime.InteropServices;
using Avalonia.Controls;
using Q.Sock.UI;

namespace Q.Sock.Client;

internal sealed class WindowsMessageNotifications : IMessageNotifications, IDisposable
{
    private readonly Window window;
    private NotificationData data;
    private bool registered;

    public WindowsMessageNotifications(Window window)
    {
        this.window = window;
        data.Size = Marshal.SizeOf<NotificationData>();
        data.Id = 1;
        data.Tooltip = "Q.Sock";
        data.Title = "";
        data.Body = "";
    }

    public bool IsActive => window.IsActive || window.OwnedWindows.Any(owned => owned.IsActive);
    public Task<bool> Enable() => Task.FromResult(OperatingSystem.IsWindows());

    public void Show(string title, string body, Guid chatId)
    {
        if (!OperatingSystem.IsWindows() || window.TryGetPlatformHandle() is not { } handle)
            return;
        data.Window = handle.Handle;
        if (!registered)
        {
            data.Icon = LoadIcon(0, 32512);
            data.Flags = 0x2 | 0x4;
            registered = Send(0, ref data);
        }
        if (!registered)
            return;
        data.Title = Limit(title, 63);
        data.Body = Limit(body, 255);
        data.Flags = 0x10;
        data.InfoFlags = 1;
        Send(1, ref data);
    }

    public void Dispose()
    {
        if (registered)
            Send(2, ref data);
        registered = false;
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

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Send(uint command, ref NotificationData data);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint icon);
}
