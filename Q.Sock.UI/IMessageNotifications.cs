namespace Q.Sock.UI;

public interface IMessageNotifications
{
    bool IsActive { get; }
    bool RequestOnConnect => true;
    Task<bool> Enable();
    void Show(string title, string body, Guid chatId, Guid sessionId, Guid? callId = null);
    void ShowMessage(string title, string body, Guid chatId, Guid sessionId, Guid messageId) =>
        Show(title, body, chatId, sessionId);
    void ShowMissedCall(string title, string body, Guid chatId, Guid sessionId, Guid callId) =>
        Show(title, body, chatId, sessionId);
    void DismissCall(Guid callId) { }
}

public interface IBrowserPushNotifications
{
    Task<string?> GetSubscription(string publicKey, bool subscribe);
    void SetActiveAccount(Guid? userId);
}
