using System.Runtime.Versioning;
using Avalonia.Controls;
using Q.Sock.Client.Services;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.UI;

namespace Q.Sock.Client;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var profile = Environment.GetEnvironmentVariable("QSOCK_PROFILE_DIRECTORY");
        if (string.IsNullOrWhiteSpace(profile))
        {
            var notifications = new WindowsMessageNotifications(this);
            Closed += (_, _) => notifications.Dispose();
            var messenger = new MessengerView(new SessionFallbackAccountRepository(new AccountStore()),
                openCallWindow: OpenCallWindow, notifications: notifications, hideToTray: notifications.HideToTray);
            notifications.OpenChat = messenger.OpenAccountNotification;
            AttachMessenger(messenger);
            return;
        }
        profile = Path.GetFullPath(profile);
        AttachMessenger(new MessengerView(
            new SessionFallbackAccountRepository(new AccountStore(profile)),
            preferences: new FileClientPreferences(profile),
            pluginCache: new FilePluginCache(Path.Combine(profile, "plugins")),
            openCallWindow: OpenCallWindow
        ));
    }

    private void AttachMessenger(MessengerView messenger)
    {
        if (OperatingSystem.IsWindows())
            ConfigureWindowsCallHost(messenger);
        Content = messenger;
    }

    [SupportedOSPlatform("windows")]
    private static void ConfigureWindowsCallHost(MessengerView messenger) =>
        messenger.CreateHostedCallView = (address, close, fallback, expand) =>
            new WindowsCallView(address, close, fallback, expand);

    private async Task OpenCallWindow(Guid callId, Uri address)
    {
        if (!OperatingSystem.IsWindows())
        {
            await Launcher.LaunchUriAsync(address);
            return;
        }
        await WindowsCallWindow.Open(this, callId, address);
    }
}
