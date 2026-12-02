using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Q.Sock.Core;
using Q.Sock.UI;

namespace Q.Sock.Android;

public sealed class MobileApplication : Avalonia.Application
{
    public override void Initialize()
    {
        ClientDiagnostics.Initialize(global::Android.App.Application.Context.FilesDir!.AbsolutePath,
            text => global::Android.Util.Log.Error("Q.Sock", text));
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
        {
            var directory = global::Android.App.Application.Context.FilesDir!.AbsolutePath;
            lifetime.MainView = new MessengerView(
                new AndroidAccountRepository(directory),
                preferences: new FileClientPreferences(directory),
                displaySettings: new AndroidDisplaySettings(),
                openCallWindow: CallActivity.Open,
                notifications: new AndroidMessageNotifications(),
                deviceName: "Android · " + (global::Android.OS.Build.Model ?? "Устройство")
            );
        }
        base.OnFrameworkInitializationCompleted();
    }
}
