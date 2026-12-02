using System.Net;
using System.Text.Json;
using Avalonia.Controls;
using Q.Sock.Core;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private const string BrowserPushRoute = "api/notifications/browser-push";
    private string? browserPushKey;
    private bool browserPushActive;
    private (Guid ChatId, Guid UserId)? pendingBrowserPush;

    private async Task RefreshBrowserPush(MessengerClient source)
    {
        if (notifications is not IBrowserPushNotifications browser)
            return;
        try
        {
            var status = await source.Get<BrowserPushStatus>(BrowserPushRoute);
            var active = status.Subscribed && status.PublicKey is { } key &&
                !string.IsNullOrWhiteSpace(await browser.GetSubscription(key, subscribe: false));
            if (source != client)
                return;
            browserPushKey = status.PublicKey;
            browserPushActive = active;
        }
        catch (HttpRequestException)
        {
            if (source == client)
            {
                browserPushKey = null;
                browserPushActive = false;
            }
        }
    }

    private ToggleSwitch BrowserPushSwitch(TextBlock notice)
    {
        var toggle = new ToggleSwitch
        {
            Content = "Уведомления при закрытой вкладке",
            IsChecked = browserPushActive,
            IsEnabled = browserPushKey is not null,
        };
        if (browserPushKey is null)
            notice.Text = "На сервере не настроен Web Push.";
        toggle.IsCheckedChanged += async (_, _) => await Run(async () =>
        {
            if (!toggle.IsEnabled || client is not { } source ||
                notifications is not IBrowserPushNotifications browser || browserPushKey is not { } key)
                return;
            toggle.IsEnabled = false;
            try
            {
                if (toggle.IsChecked == true)
                {
                    var value = await browser.GetSubscription(key, subscribe: true);
                    if (source != client)
                        return;
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        notice.Text = "Браузер не создал подписку. Проверьте разрешение и адрес HTTPS.";
                        return;
                    }
                    await StoreBrowserPush(source, value);
                    if (client == source)
                        browserPushActive = true;
                }
                else
                {
                    await source.Mutate(BrowserPushRoute, HttpMethod.Delete);
                    if (client == source)
                        browserPushActive = false;
                }
                if (source == client)
                    notice.Text = "";
            }
            finally
            {
                toggle.IsChecked = browserPushActive;
                toggle.IsEnabled = true;
            }
        });
        return toggle;
    }

    private async Task SyncBrowserPush()
    {
        if (!browserPushActive || client is not { } source ||
            notifications is not IBrowserPushNotifications browser || browserPushKey is not { } key)
            return;
        var value = await browser.GetSubscription(key, subscribe: false);
        if (source == client && !string.IsNullOrWhiteSpace(value))
            await StoreBrowserPush(source, value);
    }

    private async Task StoreBrowserPush(MessengerClient source, string value)
    {
        using var parsed = JsonDocument.Parse(value);
        var root = parsed.RootElement;
        var keys = root.GetProperty("keys");
        await source.Mutate(BrowserPushRoute, HttpMethod.Put, new
        {
            endpoint = root.GetProperty("endpoint").GetString(),
            p256dh = keys.GetProperty("p256dh").GetString(),
            auth = keys.GetProperty("auth").GetString(),
            messages = notificationsEnabled,
            mutedChats = ScopedIds("chat"),
            mutedSpaces = ScopedIds("guild"),
        });
    }

    private IEnumerable<Guid> ScopedIds(string type)
    {
        var prefix = NotificationScope(type, Guid.Empty)[..^36];
        return mutedScopes.Where(scope => scope.StartsWith(prefix, StringComparison.Ordinal))
            .Select(scope => Guid.Parse(scope[prefix.Length..]));
    }

    public Task OpenBrowserPush(Guid chatId, Guid userId) => Run(async () =>
    {
        if (!showingLogin && profile?.Id == userId)
        {
            await OpenNotificationChat(chatId);
            return;
        }
        pendingBrowserPush = (chatId, userId);
        if (!showingLogin)
            status.Text = "Выберите аккаунт, которому пришло уведомление.";
    });

    private async Task RoutePendingBrowserPush()
    {
        if (pendingBrowserPush is not { } target || target.UserId != profile?.Id)
            return;
        pendingBrowserPush = null;
        await OpenNotificationChat(target.ChatId);
    }

    private sealed record BrowserPushStatus(string? PublicKey, bool Subscribed);
}
