using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.VisualTree;
using Microsoft.Web.WebView2.Core;
using Q.Sock.UI;

namespace Q.Sock.Client;

[SupportedOSPlatform("windows")]
internal sealed class WindowsCallView : NativeControlHost
{
    private readonly Uri address;
    private readonly Action close;
    private readonly Action openWindow;
    private readonly Action<bool> expand;
    private CoreWebView2Controller? controller;
    private nint host;

    public WindowsCallView(Uri address, Action close, Action openWindow, Action<bool> expand)
    {
        this.address = address;
        this.close = close;
        this.openWindow = openWindow;
        this.expand = expand;
        LayoutUpdated += (_, _) => ResizeBrowser();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs args)
    {
        try
        {
            base.OnAttachedToVisualTree(args);
        }
        catch (InvalidOperationException error)
        {
            ClientDiagnostics.Record("Windows call attachment", error);
            Avalonia.Threading.Dispatcher.UIThread.Post(openWindow);
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        const uint style = 0x40000000 | 0x10000000 | 0x04000000 | 0x02000000;
        host = CreateWindowEx(0, "STATIC", "", style, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (host == 0)
        {
            ClientDiagnostics.Record("Windows call host", new Win32Exception(Marshal.GetLastWin32Error()));
            Avalonia.Threading.Dispatcher.UIThread.Post(openWindow);
            return base.CreateNativeControlCore(parent);
        }
        _ = StartBrowser(host);
        return new PlatformHandle(host, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        host = 0;
        controller?.Close();
        controller = null;
        if (control.Handle != 0) DestroyWindow(control.Handle);
    }

    private async Task StartBrowser(nint handle)
    {
        try
        {
            System.Drawing.Color? background = null;
            if (this.TryFindResource("background", out var resource) && resource is Avalonia.Media.ISolidColorBrush brush)
                background = System.Drawing.Color.FromArgb(brush.Color.R, brush.Color.G, brush.Color.B);
            controller = await WindowsCallBrowser.Create(address, handle, () => host == handle, close, expand, background);
            ResizeBrowser();
        }
        catch (Exception error)
        {
            ClientDiagnostics.Record("Windows inline call", error);
            if (host == handle) openWindow();
        }
    }

    private void ResizeBrowser()
    {
        if (controller is { } browser && GetClientRect(host, out var bounds))
            browser.Bounds = new System.Drawing.Rectangle(0, 0, bounds.Right, bounds.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extendedStyle, string className, string title,
        uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(nint hwnd, out NativeRect bounds);
}

[SupportedOSPlatform("windows")]
internal static class WindowsCallBrowser
{
    public static async Task<CoreWebView2Controller?> Create(Uri address, nint parent, Func<bool> isOpen, Action close,
        Action<bool>? expand = null, System.Drawing.Color? background = null)
    {
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Q.Sock", "CallWebView");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: data);
        if (!isOpen()) return null;

        var browser = await environment.CreateCoreWebView2ControllerAsync(parent);
        if (!isOpen())
        {
            browser.Close();
            return null;
        }
        var origin = address.GetLeftPart(UriPartial.Authority);
        bool IsSameOrigin(string value) => Uri.TryCreate(value, UriKind.Absolute, out var target) &&
            origin.Equals(target.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
        browser.CoreWebView2.NavigationStarting += (_, request) => request.Cancel = !IsSameOrigin(request.Uri);
        browser.CoreWebView2.NewWindowRequested += (_, request) => request.Handled = true;
        browser.CoreWebView2.WebMessageReceived += (_, message) =>
        {
            if (!IsSameOrigin(message.Source) || !isOpen()) return;
            switch (message.WebMessageAsJson)
            {
                case "\"qsock-call-ended\"":
                    Avalonia.Threading.Dispatcher.UIThread.Post(close);
                    break;
                case "\"qsock-call-expanded\"" when expand is not null:
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => expand(true));
                    break;
                case "\"qsock-call-restored\"" when expand is not null:
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => expand(false));
                    break;
            }
        };
        if (background is { } color) browser.DefaultBackgroundColor = color;
        browser.IsVisible = true;
        browser.CoreWebView2.Navigate(address.AbsoluteUri);
        return browser;
    }
}
