using System.Runtime.Versioning;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace Q.Sock.Client;

[SupportedOSPlatform("windows")]
internal sealed class WindowsCallWindow : Window
{
    private static WindowsCallWindow? current;
    private readonly Guid callId;
    private CoreWebView2Controller? controller;

    private WindowsCallWindow(Guid callId)
    {
        this.callId = callId;
        Title = "Звонок Q.Sock";
        Width = 1180;
        Height = 720;
        MinWidth = 430;
        MinHeight = 480;
        SizeChanged += (_, _) => ResizeBrowser();
        ScalingChanged += (_, _) => ResizeBrowser();
        Closed += (_, _) =>
        {
            controller?.Close();
            if (current == this)
                current = null;
        };
    }

    public static async Task Open(Window owner, Guid callId, Uri address)
    {
        if (current?.callId == callId)
        {
            current.Activate();
            return;
        }
        current?.Close();
        var window = new WindowsCallWindow(callId);
        current = window;
        window.Show(owner);
        try
        {
            await window.StartBrowser(address);
        }
        catch
        {
            window.Close();
            throw;
        }
    }

    private async Task StartBrowser(Uri address)
    {
        if (current != this || TryGetPlatformHandle() is not { } parent) return;
        controller = await WindowsCallBrowser.Create(address, parent.Handle, () => current == this, Close);
        ResizeBrowser();
    }

    private void ResizeBrowser()
    {
        if (controller is null)
            return;
        var width = (int)Math.Round(ClientSize.Width * RenderScaling);
        var height = (int)Math.Round(ClientSize.Height * RenderScaling);
        controller.Bounds = new System.Drawing.Rectangle(0, 0, width, height);
    }
}
