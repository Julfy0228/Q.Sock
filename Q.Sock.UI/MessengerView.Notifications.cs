using System.Net;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private readonly IMessageNotifications? notifications;
    private bool notificationsEnabled = true;
    private bool notificationsPermissionChecked;
    private HashSet<string> mutedScopes = [];
    private readonly Queue<Guid> recentNotifications = [];
    private Dictionary<Guid, CallMemberInfo[]> roomPresence = [];
    private int presenceRequest;

    private async Task LoadNotificationPreferences()
    {
        if (notifications is null)
            return;
        var saved = await preferences.Read("message-notifications");
        if (saved is null)
            return;
        try
        {
            using var state = JsonDocument.Parse(saved);
            var root = state.RootElement;
            if (root.TryGetProperty("enabled", out var enabled))
                notificationsEnabled = enabled.ValueKind != JsonValueKind.False;
            if (root.TryGetProperty("muted", out var muted))
                mutedScopes = muted.Deserialize<HashSet<string>>() ?? [];
        }
        catch (JsonException)
        {
            mutedScopes = [];
        }
    }

    private Task SaveNotificationPreferences() => preferences.Write(
        "message-notifications", JsonSerializer.Serialize(new { enabled = notificationsEnabled, muted = mutedScopes })
    );

    private Task ShowNotifications()
    {
        var enable = new CheckBox { Content = "Показывать уведомления о сообщениях", IsChecked = notificationsEnabled };
        var access = Text("", 12, "muted");
        enable.IsCheckedChanged += async (_, _) => await Run(async () =>
        {
            notificationsEnabled = enable.IsChecked == true;
            await SaveNotificationPreferences();
            if (notificationsEnabled && !await notifications!.Enable())
                access.Text = "Разрешите уведомления Q.Sock в настройках системы.";
            else
                access.Text = "";
        });
        var request = Button("Проверить разрешение системы", () => Run(async () =>
        {
            access.Text = await notifications!.Enable()
                ? "Система разрешает уведомления."
                : "Разрешите уведомления Q.Sock в настройках системы.";
        }));
        return ShowDialog("Уведомления", Column(enable, request, access,
            Text("Для отдельного чата, канала или пространства откройте его контекстное меню.", 12, "muted")));
    }

    private string NotificationScope(string type, Guid id) =>
        $"{client!.Server.AbsoluteUri}|{profile?.Id:D}|{type}|{id:D}";

    private void AddScopeMenu(Control control, Guid? guildId = null, ChatInfo? chat = null)
    {
        var menu = new ContextMenu();
        if (notifications is not null && client is not null && chat?.Type != "room")
        {
            var key = chat is not null ? NotificationScope("chat", chat.Id) : NotificationScope("guild", guildId!.Value);
            var item = new MenuItem();
            void Update(bool muted)
            {
                item.Header = muted ? "Включить уведомления" : "Отключить уведомления";
                item.Icon = new MaterialIcon(muted ? "NotificationsOutlined" : "NotificationsOffOutlined", 18);
            }
            Update(mutedScopes.Contains(key));
            item.Click += async (_, _) => await Run(async () =>
            {
                var muted = !mutedScopes.Remove(key);
                if (muted)
                    mutedScopes.Add(key);
                else if (notificationsEnabled)
                    await notifications.Enable();
                Update(muted);
                await SaveNotificationPreferences();
            });
            menu.Items.Add(item);
        }
        if (chat is { Type: "room", CanManage: true })
            AddMemberAction(menu, "Канал обсуждения", () => ShowRoomDiscussion(chat), icon: "ChatBubbleOutlineOutlined");
        if (menu.Items.Count > 0)
            AttachContextMenu(control, menu);
    }

    private void ShowMessageNotification(Guid chatId, JsonElement change)
    {
        if (notifications is null || !notificationsEnabled || profile is null ||
            (notifications.IsActive && (showConversation && selectedChat?.Id == chatId || callOverlay?.IsVisible == true && callDiscussionChat == chatId)) ||
            !change.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty("senderId", out var author) || !author.TryGetGuid(out var senderId) || senderId == profile.Id ||
            !value.TryGetProperty("id", out var message) || !message.TryGetGuid(out var messageId) ||
            recentNotifications.Contains(messageId) || mutedScopes.Contains(NotificationScope("chat", chatId)))
            return;
        if (value.TryGetProperty("guildId", out var guild) && guild.ValueKind == JsonValueKind.String &&
            guild.TryGetGuid(out var id) && mutedScopes.Contains(NotificationScope("guild", id)))
            return;
        recentNotifications.Enqueue(messageId);
        if (recentNotifications.Count > 100)
            recentNotifications.Dequeue();

        var title = value.GetProperty("title").GetString() ?? "Q.Sock";
        var sender = value.GetProperty("sender").GetString() ?? "";
        var preview = value.GetProperty("preview").GetString() ?? "";
        notifications.Show(title, title == sender ? preview : $"{sender}: {preview}", chatId);
    }

    private async Task RefreshRoomPresence(MessengerClient source)
    {
        var request = ++presenceRequest;
        Dictionary<Guid, CallMemberInfo[]> updated;
        try
        {
            updated = await source.Get<Dictionary<Guid, CallMemberInfo[]>>("api/calls/rooms/presence");
        }
        catch (HttpRequestException error) when (error.StatusCode == HttpStatusCode.NotFound)
        {
            updated = [];
        }
        if (client == source && request == presenceRequest)
            roomPresence = updated;
    }
}
