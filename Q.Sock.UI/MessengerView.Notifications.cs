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
    private bool callNotificationsEnabled = true;
    private CallInfo? notifiedIncomingCall;
    private readonly Queue<Guid> answeredIncomingCalls = [];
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
            if (root.TryGetProperty("calls", out var calls))
                callNotificationsEnabled = calls.ValueKind != JsonValueKind.False;
            if (root.TryGetProperty("muted", out var muted))
                mutedScopes = muted.Deserialize<HashSet<string>>() ?? [];
        }
        catch (JsonException)
        {
            mutedScopes = [];
        }
    }

    private Task SaveNotificationPreferences() => preferences.Write(
        "message-notifications", JsonSerializer.Serialize(new { enabled = notificationsEnabled, calls = callNotificationsEnabled, muted = mutedScopes })
    );

    private Task ShowNotifications()
    {
        var enable = new ToggleSwitch { Content = "Показывать уведомления о сообщениях", IsChecked = notificationsEnabled };
        var access = Text("", 12, "muted");
        enable.IsCheckedChanged += async (_, _) => await Run(async () =>
        {
            notificationsEnabled = enable.IsChecked == true;
            if (notificationsEnabled && !await notifications!.Enable())
                access.Text = "Разрешите уведомления Q.Sock в настройках системы.";
            else
                access.Text = "";
            await SaveNotificationPreferences();
            await SyncBrowserPush();
            await SyncAndroidPush();
        });
        var callSwitch = new ToggleSwitch { Content = "Уведомления о звонках", IsChecked = callNotificationsEnabled };
        callSwitch.IsCheckedChanged += async (_, _) => await Run(async () =>
        {
            callNotificationsEnabled = callSwitch.IsChecked == true;
            if (callNotificationsEnabled && !await notifications!.Enable())
                access.Text = "Разрешите уведомления Q.Sock в настройках системы.";
            if (!callNotificationsEnabled && notifiedIncomingCall is { } pending)
            {
                notifications!.DismissCall(pending.Id);
                notifiedIncomingCall = null;
            }
            await SaveNotificationPreferences();
            await SyncAndroidPush();
        });
        var request = Button("Проверить разрешение системы", () => Run(async () =>
        {
            access.Text = await notifications!.Enable()
                ? "Система разрешает уведомления."
                : "Разрешите уведомления Q.Sock в настройках системы.";
            await SyncAndroidPush();
        }));
        var settings = Column(enable, callSwitch, request, access);
        if (notifications is IBrowserPushNotifications)
        {
            var pushStatus = Text("", 12, "muted");
            settings.Children.Add(BrowserPushSwitch(pushStatus));
            settings.Children.Add(pushStatus);
        }
        if (notifications is IAndroidPushNotifications)
            settings.Children.Add(Text(androidPushRegistered
                ? "Фоновые уведомления Android подключены."
                : "Фоновые уведомления Android недоступны на этом подключении.", 12, "muted"));
        settings.Children.Add(Text("Для отдельного чата, канала или пространства откройте его контекстное меню.", 12, "muted"));
        return ShowDialog("Уведомления", settings, activity: true);
    }

    private (Guid ChatId, Guid SessionId, Guid? CallId)? pendingNotification;

    public Task OpenAccountNotification(Guid chatId, Guid sessionId, Guid? callId = null) => Run(async () =>
    {
        if (accounts.FirstOrDefault(saved => saved.SessionId == sessionId) is not { } target)
        {
            if (showingLogin)
                pendingNotification = (chatId, sessionId, callId);
            return;
        }

        if (showingLogin || !ReferenceEquals(target, account))
            await ConnectSavedAccount(target);
        if (showingLogin || !ReferenceEquals(target, account))
            return;
        if (callId is Guid incoming)
            await OpenNotificationCall(incoming);
        else
            await OpenNotificationChat(chatId);
    });

    public Task OpenNotificationCall(Guid callId) => Run(async () =>
    {
        if (client is { } source && incomingCallId != callId)
            await ShowIncomingCall(source, callId);
    });

    private void ResolveIncomingCall(Guid callId, bool answered, bool ended = false)
    {
        if (answered && !answeredIncomingCalls.Contains(callId))
        {
            answeredIncomingCalls.Enqueue(callId);
            if (answeredIncomingCalls.Count > 100)
                answeredIncomingCalls.Dequeue();
        }
        if (notifiedIncomingCall is { } pending && pending.Id == callId)
        {
            notifiedIncomingCall = null;
            notifications?.DismissCall(callId);
            if (ended && callNotificationsEnabled && account is { } saved)
                notifications?.ShowMissedCall("Пропущенный звонок", pending.Title, pending.ChatId, saved.SessionId, pending.Id);
        }
        if (incomingCallId == callId)
            CloseDialog();
    }

    private async Task ResolveUnavailableCall(MessengerClient source, Guid callId)
    {
        var ended = false;
        try
        {
            ended = (await source.Get<CallInfo>($"api/calls/{callId}")).Status == "ended";
        }
        catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
        }
        if (client == source && incomingCallId == callId)
            ResolveIncomingCall(callId, answered: false, ended);
    }

    public Task OpenNotificationChat(Guid chatId) => Run(async () =>
    {
        if (client is not { } source)
            return;
        var current = chats.FirstOrDefault(chat => chat.Id == chatId);
        if (current is null)
        {
            await RefreshWorkspace();
            if (client != source)
                return;
            current = chats.FirstOrDefault(chat => chat.Id == chatId);
        }
        if (current is not null)
        {
            CloseDialog();
            await SelectChat(current);
        }
    });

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
                SetMenuIcon(item, muted ? "NotificationsOutlined" : "NotificationsOffOutlined");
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
                await SyncBrowserPush();
            await SyncAndroidPush();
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
            (browserPushActive && !notifications.IsActive) ||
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
        if (account is { } current)
            notifications.ShowMessage(title, title == sender ? preview : $"{sender}: {preview}", chatId, current.SessionId, messageId);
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
