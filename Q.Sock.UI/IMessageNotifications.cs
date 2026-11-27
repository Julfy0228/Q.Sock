namespace Q.Sock.UI;

public interface IMessageNotifications
{
    bool IsActive { get; }
    Task<bool> Enable();
    void Show(string title, string body, Guid chatId);
}
