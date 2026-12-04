using System.Runtime.InteropServices.JavaScript;
using Q.Sock.UI;

namespace Q.Sock.Browser;

public sealed partial class BrowserMessageNotifications : IMessageNotifications, IBrowserPushNotifications
{
    internal static Func<Guid, Task>? OpenChat { get; set; }
    internal static Func<Guid, Task>? OpenCall { get; set; }
    internal static Func<Guid, Guid, Task>? OpenPush { get; set; }
    public bool IsActive => PageActive();
    public bool RequestOnConnect => false;

    [JSImport("notificationPageActive", "qsock")]
    private static partial bool PageActive();

    [JSImport("requestMessageNotifications", "qsock")]
    [return: JSMarshalAs<JSType.Promise<JSType.Boolean>>]
    public static partial Task<bool> RequestPermission();

    [JSImport("showMessageNotification", "qsock")]
    private static partial void ShowNotification(string title, string body, string chatId, string callId);

    [JSImport("showIncomingMessage", "qsock")]
    private static partial void ShowIncomingMessage(string title, string body, string chatId);

    [JSImport("dismissCallNotification", "qsock")]
    private static partial void DismissNotification(string callId);

    [JSExport]
    public static void Open(string target)
    {
        var call = target.StartsWith("call:", StringComparison.Ordinal);
        if (Guid.TryParse(call ? target[5..] : target, out var id))
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                if ((call ? OpenCall : OpenChat) is { } open)
                    await open(id);
            });
    }

    [JSImport("browserPushSubscription", "qsock")]
    [return: JSMarshalAs<JSType.Promise<JSType.String>>]
    public static partial Task<string?> GetBrowserSubscription(string publicKey, bool subscribe);

    [JSExport]
    public static void OpenPushMessage(string chat, string user)
    {
        if (Guid.TryParse(chat, out var chatId) && Guid.TryParse(user, out var userId))
            Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
            {
                if (OpenPush is { } open)
                    await open(chatId, userId);
            });
    }

    [JSImport("setBrowserPushUser", "qsock")]
    private static partial void SetBrowserPushUser(string userId);

    public void SetActiveAccount(Guid? userId) => SetBrowserPushUser(userId?.ToString("D") ?? "");

    public Task<string?> GetSubscription(string publicKey, bool subscribe) =>
        GetBrowserSubscription(publicKey, subscribe);

    public Task<bool> Enable() => RequestPermission();
    public void Show(string title, string body, Guid chatId, Guid sessionId, Guid? callId = null) =>
        ShowNotification(title, body, chatId.ToString("D"), callId?.ToString("D") ?? "");
    public void ShowMessage(string title, string body, Guid chatId, Guid sessionId, Guid messageId) =>
        ShowIncomingMessage(title, body, chatId.ToString("D"));
    public void DismissCall(Guid callId) => DismissNotification(callId.ToString("D"));
}
