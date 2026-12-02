using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Q.Sock.Plugins.Moodle;
using Q.Sock.UI;

namespace Q.Sock.Browser;

public sealed class BrowserApplication : Application
{
    public override void Initialize()
    {
        ClientDiagnostics.Initialize(log: Console.Error.WriteLine);
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        BrowserTextClipboard.Attach();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
        {
            var view = new MessengerView(
                new BrowserAccountRepository(),
                BrowserStorage.Origin(),
                BrowserStorage.ConsumeLaunchCode(),
                new BrowserCallPlatform(),
                [new MoodleClientPlugin()],
                new BrowserPreferences(),
                new BrowserQrScanner(),
                notifications: new BrowserMessageNotifications()
            );
            BrowserMessageNotifications.OpenChat = view.OpenNotificationChat;
            BrowserMessageNotifications.OpenCall = view.OpenNotificationCall;
            BrowserMessageNotifications.OpenPush = view.OpenBrowserPush;
            lifetime.MainView = view;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
