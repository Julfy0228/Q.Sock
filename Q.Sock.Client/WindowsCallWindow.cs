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
        Width = 1000;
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
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Q.Sock", "CallWebView");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: data);
        if (current != this || TryGetPlatformHandle() is not { } parent)
            return;
        var browser = await environment.CreateCoreWebView2ControllerAsync(parent.Handle);
        if (current != this)
        {
            browser.Close();
            return;
        }
        controller = browser;
        browser.CoreWebView2.NavigationStarting += (_, request) =>
            request.Cancel = !Uri.TryCreate(request.Uri, UriKind.Absolute, out var target) ||
                             !address.GetLeftPart(UriPartial.Authority).Equals(
                                 target.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);
        browser.CoreWebView2.NewWindowRequested += (_, request) => request.Handled = true;
        ResizeBrowser();
        browser.IsVisible = true;
        browser.CoreWebView2.Navigate(address.AbsoluteUri);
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
