using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Q.Sock.Core;
using Q.Sock.Core.Plugins;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI.Calls;
using Q.Sock.UI.Views;
using Q.Sock.UI.Plugins;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView : UserControl
{
    private readonly IAccountRepository accountRepository;
    private readonly string? browserOrigin;
    private readonly Func<Task<LaunchResponse?>>? receiveLaunch;
    private readonly TaskCompletionSource viewInitialized = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ICallPlatform? callPlatform;
    private readonly Func<Guid, Uri, Task>? openCallWindow;
    private readonly Action? closeHostedCall;
    private readonly Dictionary<string, ClientPlugin> clientPlugins;
    private readonly Dictionary<string, ClientPlugin> builtInPlugins;
    private readonly IPluginCache pluginCache;
    private readonly PublisherTrustStore pluginTrust;
    private readonly IPluginSignatureVerifier pluginSignatures;
    private readonly DispatcherTimer pluginTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly IClientPreferences preferences;
    private readonly IQrScanner? qrScanner;
    private readonly IDisplaySettings? displaySettings;
    private readonly string deviceName;
    private readonly Action? hideToTray;
    private readonly List<SavedAccount> accounts = [];
    private readonly Grid root = new();
    private readonly WorkspaceView workspaceView = new();
    private Grid workspace => workspaceView.Workspace;
    private StackPanel navigation => workspaceView.Navigation;
    private Grid conversation => workspaceView.Conversation;
    private TextBlock status => workspaceView.Status;
    private readonly ScrollViewer messageScroll = new();
    private readonly StackPanel messageList = new()
    {
        Spacing = 2,
        Margin = new Thickness(28, 20),
    };
    private readonly TextBox messageInput = Input("Написать сообщение…");
    private readonly List<FileInfoDto> attachments = [];
    private readonly string cacheDirectory;
    private MessengerClient? client;
    private SavedAccount? account;
    private Profile? profile;
    private ChatInfo[] chats = [];
    private GuildInfo[] guilds = [];
    private ChatInfo? selectedChat;
    private Guid? selectedGuild;
    private bool showConversation;
    private bool refreshing;
    private bool sending;
    private SendMessageRequest? retrySend;
    private readonly Dictionary<Guid, ChatMessage> outgoingMessages = [];
    private UiManifest? manifest;
    private ServerInfo? serverInfo;
    private bool refreshAgain;
    private bool refreshConversationAgain;
    private string messageSearch = "";
    private int historyPages = 1;
    private int historyRequest;

    public MessengerView(
        IAccountRepository accountRepository,
        string? browserOrigin = null,
        Func<Task<LaunchResponse?>>? receiveLaunch = null,
        ICallPlatform? callPlatform = null,
        IEnumerable<ClientPlugin>? plugins = null,
        IClientPreferences? preferences = null,
        IQrScanner? qrScanner = null,
        IMessageNotifications? notifications = null,
        IDisplaySettings? displaySettings = null,
        IPluginCache? pluginCache = null,
        IPluginSignatureVerifier? pluginSignatures = null,
        Func<Guid, Uri, Task>? openCallWindow = null,
        string? deviceName = null,
        Action? hideToTray = null,
        Action? closeHostedCall = null
    )
    {
        var culture = CultureInfo.GetCultureInfo("ru-RU");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;
        this.accountRepository = accountRepository;
        this.browserOrigin = browserOrigin;
        this.receiveLaunch = receiveLaunch;
        this.qrScanner = qrScanner;
        this.notifications = notifications;
        this.displaySettings = displaySettings;
        this.hideToTray = hideToTray;
        this.deviceName = deviceName ?? (OperatingSystem.IsBrowser() ? "Браузер · Q.Sock"
            : OperatingSystem.IsWindows() ? "Windows · " + Environment.MachineName
            : Environment.MachineName);
        this.callPlatform = callPlatform;
        this.openCallWindow = openCallWindow;
        this.closeHostedCall = closeHostedCall;
        builtInPlugins = (plugins ?? []).ToDictionary(plugin => plugin.Id);
        clientPlugins = new(builtInPlugins);
        cacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Q.Sock",
            "ui-cache"
        );
        this.preferences =
            preferences ?? new FileClientPreferences(Path.GetDirectoryName(cacheDirectory)!);
        this.pluginCache =
            pluginCache ?? new FilePluginCache(Path.Combine(cacheDirectory, "packages"));
        pluginTrust = new PublisherTrustStore(this.preferences);
        this.pluginSignatures = pluginSignatures ?? new ManagedPluginSignatureVerifier();
        pluginTimer.Tick += async (_, _) =>
        {
            if (
                client is not null
                && !showingLogin
                && dialog is null
                && activeCall is null
                && customWorkspace is null
            )
                await Run(() => RefreshClientPlugins());
        };
        TopLevel.SetAutoSafeAreaPadding(this, true);
        ConfigureThemeStyles();
        Background = Brush.Parse("#313338");
        Content = root;
        messageScroll.Content = messageList;
        messageScroll.ScrollChanged += MaintainMessageScrollOnBrowserResize;
        EnableMessageSelection();
        messageScroll.HorizontalScrollBarVisibility = Avalonia
            .Controls
            .Primitives
            .ScrollBarVisibility
            .Disabled;
        messageInput.AcceptsReturn = true;
        messageInput.MinHeight = 40;
        messageInput.Classes.Add("composer");
        messageInput.TextChanged += (_, _) => UpdateComposer();
        messageInput.MaxHeight = 140;
        messageInput.AddHandler(
            KeyDownEvent,
            async (_, args) =>
            {
                if (args.Key == Key.Escape && editedMessage is not null)
                {
                    args.Handled = true;
                    StopEditingMessage();
                }
                else if (args.Key == Key.Enter && !args.KeyModifiers.HasFlag(KeyModifiers.Shift))
                {
                    args.Handled = true;
                    await Run(SendMessage);
                }
            },
            RoutingStrategies.Tunnel
        );
        workspaceView.PanelPreferencesChanged += async () =>
        {
            UpdateLayoutMode();
            await Run(SavePanelPreferences);
        };
        workspaceView.SearchToggleRequested += SetNavigationSearch;
        workspaceView.InlineCallHeightChanged += UpdateCallLayout;
        presenceTimer.Tick += async (_, _) => await RefreshUserPresence();
        AddHandler(GotFocusEvent, InputFocused);
        KeyDown += (_, args) =>
        {
            if (args.Key == Key.Escape)
                args.Handled = Back();
        };
        SizeChanged += (_, _) => UpdateInputViewport();
        AttachedToVisualTree += async (_, _) =>
        {
            AttachInputPane();
            AttachAppearance();
            presenceTimer.Start();
            try { await Run(Initialize); }
            finally { viewInitialized.TrySetResult(); }
        };
        DetachedFromVisualTree += async (_, _) =>
        {
            DetachInputPane();
            DetachAppearance();
            CloseDialog();
            pluginTimer.Stop();
            presenceTimer.Stop();
            await LeaveCall();
            await UnloadClientPlugins();
            if (client is not null)
                await client.DisposeAsync();
        };
    }

    private async Task Initialize()
    {
        await LoadNotificationPreferences();
        await LoadCallPreferences();
        await LoadPanelPreferences();
        await LoadAppearance();
        accounts.Clear();
        accounts.AddRange(await accountRepository.LoadAsync());
        if (receiveLaunch is not null && browserOrigin is not null)
        {
            LaunchResponse? launch = null;
            try { launch = await receiveLaunch(); }
            catch (Exception error)
            {
                ClientDiagnostics.Record("Launch exchange", error);
                status.Text = "Не удалось открыть ссылку. Откройте звонок заново или войдите в аккаунт.";
            }
            if (launch is not null)
            {
                await AuthenticateLaunch(browserOrigin, launch);
                return;
            }
        }
        if (browserOrigin is not null)
        {
            await using var transport = new MessengerClient(browserOrigin);
            serverInfo = await transport.PublicGet<ServerInfo>("api/server");
        }
        ShowLogin();
        if (browserOrigin is null && refreshLoginIdentity is { } refreshIdentity)
            await refreshIdentity();
        if (pendingNotification is { } notification)
        {
            pendingNotification = null;
            if (accounts.Any(saved => saved.SessionId == notification.SessionId))
            {
                await OpenAccountNotification(notification.ChatId, notification.SessionId, notification.CallId);
                return;
            }
        }
        if (accounts.LastOrDefault() is { } saved)
        {
            try
            {
                await ConnectSavedAccount(saved);
            }
            catch (HttpRequestException)
            {
                status.Text = "Сервер сохранённого аккаунта недоступен.";
                ShowLogin();
            }
        }
    }

    public Task OpenMoodleLink(string server, string code) => Run(async () =>
    {
        await viewInitialized.Task;
        await using var transport = new MessengerClient(server);
        var deviceId = await accountRepository.GetOrCreateDeviceIdAsync();
        var launch = await transport.PublicPost<LaunchResponse>("api/auth/launch", new { code, deviceId, deviceName });
        await AuthenticateLaunch(server, launch);
    });

    private async Task AuthenticateLaunch(string server, LaunchResponse response)
    {
        await using var transport = new MessengerClient(server);
        transport.Restore(response.Auth);
        var identity = await transport.Get<Profile>("api/me");
        var saved = new SavedAccount
        {
            ServerUrl = transport.Server.AbsoluteUri,
            UserName = identity.UserName,
        };
        UpdateSession(saved, response.Auth);
        accounts.RemoveAll(item =>
            item.ServerUrl == saved.ServerUrl && item.UserName == saved.UserName
        );
        accounts.Add(saved);
        await accountRepository.SaveAsync(accounts);
        await ConnectAccount(saved);
        if (
            response.ChatId is { } chatId
            && chats.FirstOrDefault(item => item.Id == chatId) is { } chat
        )
            await SelectChat(chat);
        if (response.CallId is { } callId)
            await OpenCall(callId);
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            ClientDiagnostics.Record("Messenger action", exception);
            var message = exception switch
            {
                ApiResponseException response => response.Message,
                Microsoft.AspNetCore.SignalR.HubException error
                    when error.Message.EndsWith("HubException: Звонок завершён.", StringComparison.Ordinal)
                    => "Звонок уже завершился. Откройте голосовую комнату снова.",
                _ => "Попробуйте ещё раз.",
            };
            await ShowDialog("Не удалось выполнить действие", Column(Text(message)));
        }
    }

    private async Task Authenticate(string server, string username, string password, bool register)
    {
        username = username.Trim();

        await using var transport = new MessengerClient(server);
        var device = await accountRepository.GetOrCreateDeviceIdAsync();
        var auth = await transport.Login(
            username,
            password,
            device,
            deviceName,
            register
        );
        var saved = accounts.FirstOrDefault(item =>
            item.ServerUrl == transport.Server.AbsoluteUri && item.UserName == username
        );
        if (saved is null)
        {
            saved = new() { ServerUrl = transport.Server.AbsoluteUri, UserName = username };
            accounts.Add(saved);
        }
        if (saved.SessionId != Guid.Empty && saved.SessionId != auth.SessionId)
            (notifications as IAndroidPushNotifications)?.Forget(saved.SessionId);
        UpdateSession(saved, auth);
        expiredSavedAccounts.Remove(saved);
        await accountRepository.SaveAsync(accounts);
        await ConnectAccount(saved);
    }

    private static void UpdateSession(SavedAccount saved, AuthResponse auth)
    {
        saved.AccessToken = auth.AccessToken;
        saved.RefreshToken = auth.RefreshToken;
        saved.SessionId = auth.SessionId;
        saved.ExpiresAtUtc = auth.ExpiresAtUtc;
    }

    private async Task ConnectAccount(SavedAccount saved)
    {
        if (notifiedIncomingCall is { } pendingCall)
            ResolveIncomingCall(pendingCall.Id, answered: false);
        answeredIncomingCalls.Clear();
        await LeaveCall();
        await UnloadClientPlugins();
        if (client is not null)
            await client.DisposeAsync();
        client = new(saved.ServerUrl, sessionRefresh: accountRepository as IAccountSessionRefresh);
        androidPushRegistered = false;
        (notifications as IAndroidPushNotifications)?.SetActiveSession(null);
        browserPushActive = false;
        browserPushKey = null;
        (notifications as IBrowserPushNotifications)?.SetActiveAccount(null);
        var connectedClient = client;
        var connectedSessionId = saved.SessionId;
        avatarImages.Clear();
        knownPresence.Clear();
        presenceBadges.Clear();
        outgoingMessages.Clear();
        retrySend = null;
        recentNotifications.Clear();
        roomPresence = [];
        account = saved;
        selectedChat = null;
        selectedGuild = null;
        showConversation = false;
        client.Restore(
            new()
            {
                AccessToken = saved.AccessToken,
                RefreshToken = saved.RefreshToken,
                SessionId = saved.SessionId,
                ExpiresAtUtc = saved.ExpiresAtUtc,
            }
        );
        client.SessionChanged += session =>
        {
            UpdateSession(saved, session);
            Dispatcher.UIThread.Post(async () => await accountRepository.SaveAsync(accounts));
        };
        client.Reconnected += () => Dispatcher.UIThread.Post(async () =>
        {
            if (client == connectedClient)
                await Run(RefreshWorkspace);
        });
        client.Changed += change =>
            Dispatcher.UIThread.Post(
                async () => await Run(() => HandleWorkspaceChange(connectedClient, change))
            );
        client.SessionRevoked += () =>
            Dispatcher.UIThread.Post(async () =>
            {
                if (client != connectedClient || saved.SessionId != connectedSessionId)
                    return;
                await LeaveCall();
                if (client != connectedClient || saved.SessionId != connectedSessionId)
                    return;
                accounts.Remove(saved);
                (notifications as IAndroidPushNotifications)?.Forget(saved.SessionId);
                (notifications as IAndroidPushNotifications)?.SetActiveSession(null);
                await accountRepository.SaveAsync(accounts);
                client = null;
                await UnloadClientPlugins();
                await connectedClient.DisposeAsync();
                status.Text = "Сессия завершена";
                ShowLogin();
            });
        client.IncomingCall += incoming =>
        {
            if (incoming.TryGetProperty("id", out var id) && id.TryGetGuid(out var callId))
                Dispatcher.UIThread.Post(async () => await Run(() => ShowIncomingCall(connectedClient, callId)));
        };
        client.IncomingCallAnswered += callId => Dispatcher.UIThread.Post(() =>
        {
            if (client == connectedClient)
                ResolveIncomingCall(callId, answered: true);
        });
        await client.EnsureToken();
        profile = await client.Get<Profile>("api/me");
        (notifications as IBrowserPushNotifications)?.SetActiveAccount(profile.Id);
        await client.Connect();
        (notifications as IAndroidPushNotifications)?.SetActiveSession(saved.SessionId);
        serverInfo = await client.PublicGet<ServerInfo>("api/server");
        manifest = await client.PublicGet<UiManifest>("api/ui/manifest");
        await RefreshClientPlugins(refreshNavigation: false, fetchManifest: false);
        BuildWorkspace();
        await RefreshWorkspace();
        _ = RefreshUserPresence();
        ApplyPluginShell();
        if (client == connectedClient)
        {
            await RefreshBrowserPush(connectedClient);
            await RoutePendingBrowserPush();
        }
        if (client == connectedClient && profile is { } connectedProfile)
            await SaveAccountPortrait(saved, connectedClient, connectedProfile);
        if (browserOrigin is null)
            pluginTimer.Start();
        if (notifications is { RequestOnConnect: true } && (notificationsEnabled || callNotificationsEnabled) && !notificationsPermissionChecked)
        {
            notificationsPermissionChecked = true;
            await notifications.Enable();
        }
        _ = SyncAndroidPush();
    }

    private async Task ShowIncomingCall(MessengerClient source, Guid callId)
    {
        if (client != source || answeredIncomingCalls.Contains(callId) ||
            activeCallId == callId || incomingCallId == callId)
            return;
        CallInfo call;
        try
        {
            call = await source.Get<CallInfo>($"api/calls/{callId}");
        }
        catch (HttpRequestException error) when (error.StatusCode is
            System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Forbidden)
        {
            return;
        }
        if (client != source || call.Status != "live" || activeCallId == callId ||
            incomingCallId == callId || answeredIncomingCalls.Contains(callId))
            return;
        var name = call.OrganizerName ?? call.Title;
        var avatar = UserAvatar(name, call.OrganizerId, call.OrganizerAvatarVersion, 64, interactive: false);
        avatar.HorizontalAlignment = HorizontalAlignment.Center;
        var answer = IconButton("Call", "Ответить", () => Run(async () =>
        {
            ResolveIncomingCall(call.Id, answered: false);
            await OpenCall(call.Id);
        }), compact: true);
        answer.Classes.Add("primary");
        answer.Content = new MaterialIcon("Call", 22, Brushes.White);
        var decline = IconButton("CallEnd", "Отклонить", () =>
        {
            ResolveIncomingCall(call.Id, answered: true);
            return Task.CompletedTask;
        }, compact: true);
        decline.Classes.Add("danger");
        decline.Content = new MaterialIcon("CallEnd", 22, Brushes.White);
        var actions = Row(answer, decline);
        actions.HorizontalAlignment = HorizontalAlignment.Center;
        var identity = Text(name, 19, strong: true);
        identity.HorizontalAlignment = HorizontalAlignment.Center;
        await ShowDialog("Входящий звонок", Column(avatar, identity, actions), 360);
        incomingCallId = call.Id;
        if (callNotificationsEnabled && notifications is not null && account is { } saved)
        {
            notifiedIncomingCall = call;
            if (!notifications.IsActive)
                notifications.Show("Входящий звонок", call.Title, call.ChatId, saved.SessionId, call.Id);
        }
    }

    private async Task HandleWorkspaceChange(MessengerClient source, JsonElement change)
    {
        if (client != source)
            return;
        if (change.TryGetProperty("kind", out var action))
        {
            if (action.GetString() == "call-presence")
            {
                await RefreshRoomPresence(source);
                if (client == source)
                    RebuildNavigation();
                return;
            }
            if (action.GetString() == "avatar" && !change.TryGetProperty("guildId", out _))
                await RefreshProfileAvatar(source);
        }
        if (
            change.TryGetProperty("kind", out var kind)
            && kind.GetString() is "message" or "read"
            && change.TryGetProperty("chatId", out var chat)
            && chat.TryGetGuid(out var chatId)
        )
        {
            if (kind.GetString() == "message")
                ShowMessageNotification(chatId, change);
            try
            {
                if (selectedChat?.Id == chatId && showConversation)
                    await LoadMessages(preserveScroll: true);
                if (client == source && callDiscussionChat == chatId)
                    await RefreshCallDiscussion();
            }
            finally
            {
                if (client == source)
                    await RefreshWorkspace(refreshConversation: false);
            }
            return;
        }
        await RefreshWorkspace();
    }

    private int workspaceRevision;

    private Task RefreshWorkspace() => RefreshWorkspace(refreshConversation: true);

    private async Task RefreshWorkspace(bool refreshConversation)
    {
        var source = client;
        if (source is null)
            return;
        if (refreshing)
        {
            refreshAgain = true;
            refreshConversationAgain |= refreshConversation;
            return;
        }
        refreshAgain = false;
        refreshConversationAgain = false;
        refreshing = true;
        try
        {
            var revision = workspaceRevision;
            var updatedChats = await source.Get<ChatInfo[]>("api/chats");
            if (client != source || revision != workspaceRevision)
                return;
            chats = updatedChats;
            if (refreshConversation)
            {
                var updatedGuilds = await source.Get<GuildInfo[]>("api/guilds");
                var updatedCalls = await source.Get<CallInfo[]>("api/calls");
                await RefreshRoomPresence(source);
                if (client != source || revision != workspaceRevision)
                    return;
                guilds = updatedGuilds;
                availableCalls = updatedCalls;
                if (
                    incomingCallId is { } pending &&
                    !availableCalls.Any(call => call.Id == pending && call.Status == "live")
                )
                    await ResolveUnavailableCall(source, pending);
            }
            RebuildNavigation();
            if (refreshConversation && activeCall is not null)
            {
                UpdateCallDiscussionChannel();
                await RefreshCallDiscussion();
            }
            if (client != source)
                return;
            if (selectedChat is not null)
            {
                selectedChat = chats.FirstOrDefault(item => item.Id == selectedChat.Id);
                if (selectedChat is not null)
                {
                    if (refreshConversation)
                    {
                        RefreshLessonBanner();
                        await LoadConversationMembers();
                        if (client == source && showConversation)
                            await LoadMessages(preserveScroll: true);
                    }
                }
                else
                {
                    attachments.Clear();
                    showConversation = false;
                    ShowEmptyConversation(
                        "Чат больше недоступен",
                        "Выберите другой диалог или пространство."
                    );
                    UpdateLayoutMode();
                }
            }
        }
        finally
        {
            refreshing = false;
        }
        if (refreshAgain)
            await RefreshWorkspace(refreshConversationAgain);
    }

    private async Task SelectChat(ChatInfo chat)
    {
        if (chat.Type == "room")
        {
            if (selectedGuild != chat.GuildId && guilds.FirstOrDefault(guild => guild.Id == chat.GuildId) is { } guild)
                await NavigateToGuild(guild);
            await StartCallForChat(chat);
            return;
        }
        if (workspaceView.Activity.IsVisible)
            CloseDialog();
        StopEditingMessage();
        if (selectedGuild == chat.GuildId && workspaceView.NavigationScroller.IsEffectivelyVisible)
            navigationOffset = workspaceView.NavigationScroller.Offset;
        selectedMessages.Clear();
        selectionAnchor = null;
        if (selectedChat?.Id != chat.Id)
        {
            messageList.Children.Clear();
            messageScroll.Offset = default;
        }
        selectedChat = chat;
        if (chat.Type == "channel" && chat.GuildId is { } spaceId)
            lastSpaceChannels[spaceId] = chat.Id;
        membersOpen = null;
        conversationMembers = [];
        memberList.Children.Clear();
        selectedGuild = chat.GuildId;
        navigationSection = chat.GuildId is null ? "Чаты" : "Пространства";
        messageSearch = "";
        historyPages = 1;
        historyOffset = 0;
        attachments.Clear();
        messageInput.Text = "";
        retrySend = null;
        BuildConversation(chat);
        showConversation = true;
        RebuildNavigation();
        UpdateLayoutMode();
        RefreshLessonBanner();
        if (Bounds.Width >= 760 && !OperatingSystem.IsAndroid() && !OperatingSystem.IsIOS())
            FocusChatComposer(chat.Id);
        await Task.WhenAll(LoadConversationMembers(), LoadMessages());
    }

    private async Task LoadMessages(bool showOlder = false, Vector? restoreOffset = null, bool preserveScroll = false)
    {
        var source = client;
        if (selectedChat is null || selectedChat.Type == "room" || source is null)
            return;
        var currentChat = selectedChat.Id;
        var request = ++historyRequest;
        var search = messageSearch;
        var query = Uri.EscapeDataString(search);
        var offset = search.Length == 0 ? historyOffset : 0;
        var messages = new List<ChatMessage>();
        var hasOlder = false;
        var pages = historyPages;
        for (var page = 0; page < pages; page++)
        {
            var batch = await source.Get<ChatMessage[]>(
                $"api/chats/{currentChat}/messages?offset={offset + page * 100}&search={query}"
            );
            if (client != source || selectedChat?.Id != currentChat || request != historyRequest)
                return;
            messages.AddRange(batch);
            hasOlder = batch.Length == 100;
            if (!hasOlder)
                break;
        }
        if (client != source || selectedChat?.Id != currentChat || request != historyRequest)
            return;
        if (preserveScroll && !MessageScrollAtEnd())
            restoreOffset ??= messageScroll.Offset;
        messageList.Children.Clear();
        if (offset > 0)
            messageList.Children.Add(Button("К последним сообщениям", () => Run(async () =>
            {
                historyPages = 1;
                historyOffset = 0;
                await LoadMessages();
            })));
        if (hasOlder && historyPages < 1000)
            messageList.Children.Add(
                Button(
                    "Показать более ранние сообщения",
                    () =>
                        Run(async () =>
                        {
                            historyPages++;
                            await LoadMessages(showOlder: true);
                        })
                )
            );
        ReconcileOutgoingMessages(messages);
        if (search.Length == 0 && offset == 0)
            AppendOutgoingMessages(messages, currentChat);

        DateTime? previousDate = null;
        ChatMessage? previousMessage = null;
        foreach (
            var message in messages
                .DistinctBy(message => message.Id)
                .OrderBy(message => message.SentAtUtc)
        )
        {
            var localDate = DateTime
                .SpecifyKind(message.SentAtUtc, DateTimeKind.Utc)
                .ToLocalTime()
                .Date;
            if (localDate != previousDate)
            {
                var day = Text(
                    localDate == DateTime.Today
                        ? "Сегодня"
                        : localDate.ToString(
                            "d MMMM yyyy",
                            System.Globalization.CultureInfo.GetCultureInfo("ru-RU")
                        ),
                    11,
                    "muted"
                );
                day.HorizontalAlignment = HorizontalAlignment.Center;
                day.Margin = new Thickness(0, 10, 0, 6);
                messageList.Children.Add(day);
                previousDate = localDate;
                previousMessage = null;
            }
            var grouped = search.Length == 0 && CanGroupMessages(previousMessage, message);
            var row = CreateMessageRow(message, grouped, pending: message.Id == message.ClientOperationId);
            if (!grouped && previousMessage is not null)
                row.Margin = new Thickness(0, 12, 0, 0);
            messageList.Children.Add(row);
            previousMessage = message;
        }
        if (messages.Count == 0)
            messageList.Children.Add(
                Card(
                    search.Length > 0
                        ? Column(Text("Сообщения не найдены", 18, strong: true))
                        : Column(Text("Начните разговор", 18, strong: true),
                            Text("Сообщения и файлы этого чата появятся здесь.", 13, "muted"))
                )
            );
        Dispatcher.UIThread.Post(
            () =>
            {
                if (client != source || selectedChat?.Id != currentChat || request != historyRequest)
                    return;
                if (restoreOffset is Vector position)
                    messageScroll.Offset = position;
                else if (showOlder)
                    messageScroll.Offset = default;
                else
                    messageScroll.ScrollToEnd();
            },
            DispatcherPriority.Loaded
        );
        if (search.Length > 0 || offset > 0)
            return;
        await source.Mutate($"api/chats/{currentChat}/read", HttpMethod.Post);
        if (
            client == source
            && chats.FirstOrDefault(chat => chat.Id == currentChat) is { UnreadCount: > 0 } readChat
        )
        {
            readChat.UnreadCount = 0;
            RebuildNavigation();
        }
    }

    private void ReconcileOutgoingMessages(IEnumerable<ChatMessage> messages)
    {
        foreach (var delivered in messages)
            if (delivered.ClientOperationId is Guid operation)
                outgoingMessages.Remove(operation);
    }

    private void AppendOutgoingMessages(List<ChatMessage> messages, Guid chatId)
    {
        foreach (var outgoing in outgoingMessages.Values)
            if (outgoing.ChatId == chatId && messages.All(delivered => delivered.Id != outgoing.Id))
                messages.Add(outgoing);
    }

    private async Task SendMessage()
    {
        if (client is not { } source || selectedChat is not { } chat || profile is not { } author || sending)
            return;
        var text = messageInput.Text ?? "";
        var editing = editedMessage;
        if (string.IsNullOrWhiteSpace(text) && (editing is not null || attachments.Count == 0))
            return;
        sending = true;
        UpdateComposer();
        try
        {
            if (editing is not null)
            {
                await client.Mutate($"api/messages/{editing.Id}", HttpMethod.Patch, new { text });
                if (editedMessage == editing)
                    StopEditingMessage();
                await LoadMessages();
                return;
            }
            var files = attachments.ToArray();
            var ids = files.Select(file => file.Id).ToArray();
            var request = retrySend is { } retry && retry.Text == text && retry.AttachmentIds.SequenceEqual(ids)
                ? retry
                : new SendMessageRequest { Text = text, ClientOperationId = Guid.NewGuid(), AttachmentIds = ids };
            retrySend = request;
            var operation = request.ClientOperationId;
            var optimistic = new ChatMessage
            {
                Id = operation,
                ClientOperationId = operation,
                ChatId = chat.Id,
                SenderId = author.Id,
                SenderName = DisplayName,
                AvatarVersion = author.AvatarVersion,
                Text = text.Trim(),
                SentAtUtc = DateTime.UtcNow,
                Attachments = files,
            };
            outgoingMessages[operation] = optimistic;
            if (messageSearch.Length == 0 && historyOffset == 0)
            {
                var previous = messageList.Children.OfType<Border>().LastOrDefault(row => row.Tag is ChatMessage)?.Tag as ChatMessage;
                messageList.Children.Add(CreateMessageRow(optimistic, CanGroupMessages(previous, optimistic), pending: true));
                Dispatcher.UIThread.Post(() =>
                {
                    if (client == source && selectedChat?.Id == chat.Id) messageScroll.ScrollToEnd();
                }, DispatcherPriority.Loaded);
            }

            try
            {
                var response = await source.Post<JsonElement>($"api/chats/{chat.Id}/messages", request);
                optimistic.Id = response.GetProperty("id").GetGuid();
            }
            catch
            {
                if (outgoingMessages.Remove(operation))
                {
                    var pending = messageList.Children.OfType<Border>().FirstOrDefault(row => ReferenceEquals(row.Tag, optimistic));
                    if (pending is not null) messageList.Children.Remove(pending);
                    throw;
                }
            }

            if (client == source && selectedChat?.Id == chat.Id)
            {
                retrySend = null;
                attachments.RemoveAll(file => ids.Contains(file.Id));
                if (messageInput.Text == text) messageInput.Text = "";
                RefreshAttachments();
                var pending = messageList.Children.OfType<Border>().FirstOrDefault(row => ReferenceEquals(row.Tag, optimistic));
                if (pending is not null)
                {
                    var index = messageList.Children.IndexOf(pending);
                    var previous = index > 0 && messageList.Children[index - 1] is Border prior ? prior.Tag as ChatMessage : null;
                    messageList.Children[index] = CreateMessageRow(optimistic, CanGroupMessages(previous, optimistic));
                }
                await LoadMessages();
            }
        }
        finally
        {
            sending = false;
            UpdateComposer();
        }
    }

    private async Task UploadFile()
    {
        if (client is not { } source || selectedChat is not { } chat || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(
            new() { Title = "Прикрепить файлы", AllowMultiple = true }
        );
        foreach (var file in files)
        {
            if (client != source || selectedChat?.Id != chat.Id)
                return;
            await using var stream = await file.OpenReadAsync();
            await AddChatFile(chat.Id, stream, file.Name);
        }
    }

    private Task AddChatFile(Guid chatId, Stream stream, string name)
    {
        if (client is not { } source || selectedChat?.Id != chatId || editedMessage is not null || sending)
            return Task.CompletedTask;
        return AttachmentInput.UploadPhoto(stream, name, async (input, fileName) =>
        {
            if (client != source || selectedChat?.Id != chatId) return;
            var uploaded = await source.Upload<FileInfoDto>($"api/chats/{chatId}/files", input, fileName);
            if (client != source || selectedChat?.Id != chatId) return;
            attachments.Add(uploaded);
            RefreshAttachments();
        });
    }

    private async Task SaveFile(FileInfoDto file)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null || client is null)
            return;
        var destination = await top.StorageProvider.SaveFilePickerAsync(
            new() { SuggestedFileName = file.Name }
        );
        if (destination is null)
            return;
        var bytes = await client.Download($"api/files/{file.Id}");
        await using var stream = await destination.OpenWriteAsync();
        await stream.WriteAsync(bytes);
    }

    private async Task PreviewCode(FileInfoDto file, string language)
    {
        if (client is not { } source)
            return;
        var bytes = await source.DownloadLimited($"api/files/{file.Id}", 1024 * 1024);
        if (client != source)
            return;

        var code = System.Text.Encoding.UTF8.GetString(bytes);
        var block = MarkdownView.CodeBlock(code, language);
        await ShowDialog(file.Name, block);
    }

    private Task EditMessage(ChatMessage message)
    {
        if (sending || selectedChat?.Id != message.ChatId)
            return Task.CompletedTask;
        if (editedMessage is null)
            draftBeforeEdit = messageInput.Text;
        editedMessage = message;
        editingBanner.Children.Clear();
        var label = Ellipsis("Редактирование сообщения", 13, "secondary");
        label.VerticalAlignment = VerticalAlignment.Center;
        editingBanner.Children.Add(label);
        var cancel = IconButton("Close", "Отменить редактирование", () =>
        {
            StopEditingMessage();
            return Task.CompletedTask;
        }, compact: true);
        Grid.SetColumn(cancel, 1);
        editingBanner.Children.Add(cancel);
        editingBanner.IsVisible = true;
        attachmentList.IsVisible = false;
        messageInput.Text = message.Text;
        messageInput.Focus();
        messageInput.CaretIndex = message.Text.Length;
        UpdateComposer();
        return Task.CompletedTask;
    }

    private void StopEditingMessage()
    {
        if (editedMessage is null)
            return;
        editedMessage = null;
        editingBanner.IsVisible = false;
        messageInput.Text = draftBeforeEdit ?? "";
        draftBeforeEdit = null;
        RefreshAttachments();
        UpdateComposer();
    }

    private async Task ShowTextForm(
        string title,
        string label,
        string initial,
        Func<string, Task> submit
    )
    {
        var input = Input(label, initial);
        await ShowDialog(title, Column(input, SubmitName(input, "Сохранить", async name =>
        {
            var form = dialog;
            await submit(name);
            if (dialog == form)
                CloseDialog();
        })));
    }

    private Button SubmitName(TextBox input, string label, Func<string, Task> submit)
    {
        var submitting = false;
        Button button = null!;
        void UpdateEnabled() => button.IsEnabled = !submitting && !string.IsNullOrWhiteSpace(input.Text);
        button = Button(label, () => Run(async () =>
        {
            var name = input.Text?.Trim() ?? "";
            if (submitting || name.Length == 0)
                return;
            if (name.Length > 100)
            {
                await ShowDialog("Проверьте название", Text("Название может содержать до 100 символов."));
                return;
            }
            submitting = true;
            UpdateEnabled();
            try
            {
                await submit(name);
            }
            finally
            {
                submitting = false;
                UpdateEnabled();
            }
        }));
        input.MaxLength = Math.Max(100, input.Text?.Length ?? 0);
        input.TextChanged += (_, _) => UpdateEnabled();
        UpdateEnabled();
        return button;
    }

    private Guid? incomingCallId;
    private Border? dialog;

    private static void Detach(Control control)
    {
        if (control.Parent is Panel panel)
            panel.Children.Remove(control);
        else if (control.Parent is ContentControl content)
            content.Content = null;
        else if (control.Parent is Decorator decorator)
            decorator.Child = null;
    }

    private Control[] disabledDialogBackground = [];
    private Action? updateDialogLayout;

    private Task ShowDialog(string title, Control body, double maxWidth = 600, bool activity = false)
    {
        CloseDialog();
        if (activeCall is not null)
            activeCall.View.IsVisible = false;
        var fullScreen = activity && Bounds.Width < 760;
        var docked = activity && !showingLogin && Bounds.Width >= 760;
        var page = fullScreen || docked;
        var heading = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(page ? "Auto,*" : "*,Auto"),
            ColumnSpacing = 8,
        };
        var headingText = Text(title, 22);
        headingText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(headingText, page ? 1 : 0);
        heading.Children.Add(headingText);
        var close = IconButton(
            page ? "ArrowBack" : "Close",
            page ? "Назад" : "Закрыть",
            () =>
            {
                CloseDialog();
                return Task.CompletedTask;
            },
            compact: true
        );
        Grid.SetColumn(close, page ? 0 : 1);
        heading.Children.Add(close);
        var card = Card(
            new ScrollViewer
            {
                Content = Column(heading, body),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            }
        );
        var layer = new Border { Child = card, ZIndex = 20 };
        dialog = layer;
        bool? previousDocked = null;
        bool? previousPage = null;
        updateDialogLayout = () =>
        {
            docked = activity && !showingLogin && Bounds.Width >= 760;
            page = docked || activity && Bounds.Width < 760;
            if (previousPage != page)
            {
                heading.ColumnDefinitions = new ColumnDefinitions(page ? "Auto,*" : "*,Auto");
                Grid.SetColumn(headingText, page ? 1 : 0);
                Grid.SetColumn(close, page ? 0 : 1);
                var label = page ? "Назад" : "Закрыть";
                close.Content = new MaterialIcon(page ? "ArrowBack" : "Close", 20);
                Avalonia.Automation.AutomationProperties.SetName(close, label);
                ToolTip.SetTip(close, label);
                card.Bind(Border.BackgroundProperty,
                    new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension(page ? "chrome" : "background"));
                card.CornerRadius = new CornerRadius(page ? 0 : 14);
                card.VerticalAlignment = page ? VerticalAlignment.Stretch : VerticalAlignment.Center;
                card.HorizontalAlignment = HorizontalAlignment.Stretch;
                card.MaxWidth = page ? double.PositiveInfinity : maxWidth;
                previousPage = page;
            }
            card.Margin = new Thickness(page ? 0 : Bounds.Width < 760 ? 12 : 20);
            card.MaxHeight = Math.Max(0, ContentViewport.Height - card.Margin.Top - card.Margin.Bottom);
            if (previousDocked == docked)
                return;
            Detach(layer);
            foreach (var control in disabledDialogBackground)
                control.IsEnabled = true;
            disabledDialogBackground = [];
            workspaceView.Activity.IsVisible = docked;
            layer.Background = docked ? Brushes.Transparent : Brush.Parse("#BB080A10");
            if (docked)
                workspaceView.Activity.Children.Add(layer);
            else
            {
                disabledDialogBackground = root.Children.Where(control => control.IsEnabled).ToArray();
                foreach (var control in disabledDialogBackground)
                    control.IsEnabled = false;
                root.Children.Add(layer);
            }
            KeyboardNavigation.SetTabNavigation(layer,
                docked ? KeyboardNavigationMode.Continue : KeyboardNavigationMode.Cycle);
            previousDocked = docked;
        };
        UpdateLayoutMode();
        heading.Focusable = true;
        heading.FocusAdorner = null;
        KeyboardNavigation.SetIsTabStop(heading, false);
        var opened = dialog;
        Dispatcher.UIThread.Post(() =>
        {
            if (dialog == opened && dialog?.IsKeyboardFocusWithin != true)
                heading.Focus();
        }, DispatcherPriority.Input);
        return Task.CompletedTask;
    }

    private void CloseDialog()
    {
        if (incomingCallId is { } incoming && notifiedIncomingCall?.Id == incoming)
        {
            notifications?.DismissCall(incoming);
            notifiedIncomingCall = null;
        }
        incomingCallId = null;
        var closed = dialogClosed;
        dialogClosed = null;
        if (dialog is not null)
            Detach(dialog);
        dialog = null;
        updateDialogLayout = null;
        if (workspaceView.Activity.IsVisible)
        {
            workspaceView.Activity.IsVisible = false;
            UpdateLayoutMode();
        }
        foreach (var control in disabledDialogBackground)
            control.IsEnabled = true;
        disabledDialogBackground = [];
        if (activeCall is not null)
            activeCall.View.IsVisible = callOverlay?.IsVisible == true;
        UpdateCallLayout();
        UpdateInlineCallPresentation();
        closed?.Invoke();
    }
}
