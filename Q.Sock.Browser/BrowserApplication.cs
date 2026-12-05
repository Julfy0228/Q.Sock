using Avalonia;
using System.Text.Json;
using Q.Sock.Shared.Models.Auth;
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
        BrowserTextClipboard.Attach();
        BrowserMobileInput.Attach();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime lifetime)
        {
            var view = new MessengerView(
                new BrowserAccountRepository(),
                BrowserStorage.Origin(),
                ReceiveLaunch,
                new BrowserCallPlatform(),
                [new MoodleClientPlugin()],
                new BrowserPreferences(),
                new BrowserQrScanner(),
                notifications: new BrowserMessageNotifications(),
                closeHostedCall: BrowserStorage.CloseHostedCall
            )
            {
                EmbeddedCall = BrowserStorage.IsEmbeddedCall(),
                HostedCallExpansionChanged = BrowserStorage.SetHostedCallExpanded,
            };
            BrowserMessageNotifications.OpenChat = view.OpenNotificationChat;
            BrowserMessageNotifications.OpenCall = view.OpenNotificationCall;
            BrowserMessageNotifications.OpenPush = view.OpenBrowserPush;
            lifetime.MainView = view;
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task<LaunchResponse?> ReceiveLaunch()
    {
        var result = await BrowserStorage.ReceiveLaunch();
        return result switch
        {
            "" => null,
            "failed" => throw new InvalidOperationException("Ссылка входа недоступна."),
            _ => JsonSerializer.Deserialize(result, BrowserJsonContext.Default.LaunchResponse)
                ?? throw new JsonException("Сервер не вернул данные входа."),
        };
    }
}
