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
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        BrowserTextClipboard.Attach();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
            lifetime.MainView = new MessengerView(
                new BrowserAccountRepository(),
                BrowserStorage.Origin(),
                BrowserStorage.ConsumeLaunchCode(),
                new BrowserCallPlatform(),
                [new MoodleClientPlugin()],
                new BrowserPreferences(),
                new BrowserQrScanner()
            );
        base.OnFrameworkInitializationCompleted();
    }
}
