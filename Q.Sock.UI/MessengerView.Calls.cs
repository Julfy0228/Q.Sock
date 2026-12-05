using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Calls;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private ICallSession? activeCall;
    private Guid? activeCallId;
    private Border? callOverlay;
    private Border? minimizedCallBar;
    private Grid? callContent;
    private Border? callHeader;
    private Border? callFooter;
    private Border? callVideoPanel;
    private Border? callChatPanel;
    private Border? callMembersPanel;
    private bool callMembersOpen;
    private bool callVideoExpanded;
    private bool? callDiscussionOpen;
    private TextBlock? callDiscussionTitle;
    private Button? callDiscussionButton;
    private StackPanel? callDiscussion;
    private Guid? callDiscussionChat;
    private bool openingCallView;
    private Guid? inlineCallChat;
    private bool callMinimized;
    private ScreenShareOptions screenOptions = new();
    private MicrophoneOptions microphoneOptions = new();
    public bool EmbeddedCall { get; init; }
    public Action<bool>? HostedCallExpansionChanged { private get; init; }

    private async Task LoadCallPreferences()
    {
        if (await preferences.Read("call-screen") is { } share)
        {
            try
            {
                if (JsonSerializer.Deserialize<ScreenShareOptions>(share) is { } screen &&
                    screen.MaxSide is 480 or 720 or 1080 && screen.FramesPerSecond is 15 or 30 or 60)
                    screenOptions = screen;
            }
            catch (JsonException) { }
        }
        if (await preferences.Read("call-microphone") is { } microphone)
        {
            try { microphoneOptions = JsonSerializer.Deserialize<MicrophoneOptions>(microphone) ?? new(); }
            catch (JsonException) { }
        }
    }

    private async Task OpenLessonReminder(Guid callId)
    {
        if (client is not { } source)
            return;
        var lesson = await source.Get<CallInfo>($"api/calls/{callId}");
        if (source != client || lesson.StartsAtUtc is not DateTime starts)
            return;

        var local = DateTime.SpecifyKind(starts, DateTimeKind.Utc).ToLocalTime();
        var details = Column(Text(lesson.Title, 20, strong: true),
            Text($"{local:dd.MM.yyyy HH:mm} · {lesson.DurationMinutes} мин", 14, "secondary"));
        if (lesson.Status == "live")
            details.Children.Add(Primary("Войти в занятие", () => Run(() => OpenCall(callId))));
        else if (lesson.Status == "ended")
            details.Children.Add(Text("Занятие завершено", 13, "muted"));
        await ShowDialog("Занятие", details, 460);
    }

    private static void SetMicIcon(Button button, bool enabled, double size)
    {
        var icon = new MaterialIcon(enabled ? "Mic" : "MicOff", size);
        if (!enabled) icon.Bind(MaterialIcon.ForegroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("dangerText"));
        button.Content = icon;
    }

    private static void SetMediaAction(Button button, string label)
    {
        if (!OperatingSystem.IsAndroid()) ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
    }

    private async Task ShowCall(Guid callId)
    {
        if (openingCallView)
            return;
        openingCallView = true;
        try { await OpenCallView(callId); }
        finally { openingCallView = false; }
    }

    private async Task OpenCallView(Guid callId)
    {
        if (activeCallId == callId && callOverlay is not null && activeCall is not null)
        {
            if (inlineCallChat is { } chatId && (selectedChat?.Id != chatId || !showConversation)
                && chats.FirstOrDefault(chat => chat.Id == chatId) is { } savedChat)
                await SelectChat(savedChat);
            callMinimized = false;
            callOverlay.IsVisible = true;
            activeCall!.View.IsVisible = true;
            workspaceView.SetCallDock(null);
            UpdateLayoutMode();
            return;
        }
        await LeaveCall();
        if (client is not { } source) return;
        var call = await source.Get<CallInfo>($"api/calls/{callId}");
        if (source != client) return;
        var callChat = chats.FirstOrDefault(chat => chat.Id == call.ChatId);
        if (!EmbeddedCall && callChat is { Type: "direct" } && Bounds.Width >= 760)
        {
            CloseDialog();
            if (selectedChat?.Id != callChat.Id || !showConversation) await SelectChat(callChat);
            if (source != client) return;
            inlineCallChat = callChat.Id;
        }
        var notice = Text("", 12, "muted");
        var session = callPlatform!.Create(
            source,
            message => Dispatcher.UIThread.Post(() => notice.Text = message)
        );
        session.ApplyTheme(currentTheme);
        session.AvatarSelected += (id, name, version) =>
        {
            if (!ReferenceEquals(activeCall, session) || id == profile?.Id) return;
            _ = Run(() => OpenPersonCard(name, id, version));
        };
        activeCall = session;
        activeCallId = callId;
        var state = Text("Подключение…", 12, "muted");
        var sharing = false;
        Task RequestShare() => ShowScreenShareOptions();
        var microphone = IconButton(
            "MicOff",
            "Включить микрофон",
            () => Run(session.ToggleMicrophone),
            compact: true
        );
        var camera = IconButton(
            "VideocamOffOutlined",
            "Включить камеру",
            () => Run(session.ToggleCamera),
            compact: true
        );
        var screen = IconButton(
            "ScreenShareOutlined",
            "Показать экран",
            RequestShare,
            compact: true
        );
        var dockMic = IconButton("MicOff", "Включить микрофон", () => Run(session.ToggleMicrophone), compact: true);
        var dockCamera = IconButton("VideocamOffOutlined", "Включить камеру", () => Run(session.ToggleCamera), compact: true);
        var dockScreen = IconButton("ScreenShareOutlined", "Показать экран", RequestShare, compact: true);
        Task ShowScreenShareOptions()
        {
            var resolution = new ComboBox { ItemsSource = new[] { 480, 720, 1080 }, SelectedItem = screenOptions.MaxSide };
            var fps = new ComboBox { ItemsSource = new[] { 15, 30, 60 }, SelectedItem = screenOptions.FramesPerSecond };
            var audio = new ToggleSwitch { Content = "Передавать звук", IsChecked = screenOptions.IncludeAudio,
                IsVisible = !OperatingSystem.IsAndroid() };
            var display = new ToggleSwitch { Content = "Только весь экран", IsChecked = screenOptions.EntireDisplay,
                IsVisible = OperatingSystem.IsAndroidVersionAtLeast(34) };
            audio.IsEnabled = display.IsEnabled = !sharing;
            var start = Primary(sharing ? "Применить" : "Начать демонстрацию", () =>
            {
                screenOptions = new((int)(resolution.SelectedItem ?? 720), (int)(fps.SelectedItem ?? 30),
                    audio.IsVisible && audio.IsChecked == true, display.IsVisible && display.IsChecked == true);
                CloseDialog();
                return Run(async () =>
                {
                    await session.ToggleScreen(screenOptions);
                    await preferences.Write("call-screen", JsonSerializer.Serialize(screenOptions));
                });
            });
            var sourceHint = OperatingSystem.IsAndroidVersionAtLeast(34) ? "Приложение или экран выбираются в системном окне."
                : OperatingSystem.IsAndroid() ? "На этой версии Android доступна демонстрация всего экрана."
                : "Экран, окно или вкладку выберите в окне захвата. Доступность звука зависит от источника.";
            return ShowDialog("Демонстрация экрана", Column(Field("Длинная сторона, пикселей", resolution),
                Field("Кадров в секунду", fps), audio, display, Text(sourceHint, 13, "muted"), start), 420);
        }
        async Task ShowMicrophoneOptions()
        {
            var noise = new ToggleSwitch { Content = "Подавление шума", IsChecked = microphoneOptions.NoiseSuppression };
            var microphones = await session.GetMicrophones();
            if (activeCall != session) return;
            var options = new[] { new MicrophoneDevice("", "Системный микрофон") }.Concat(microphones).ToArray();
            var devices = new ComboBox { ItemsSource = options.Select(device => device.Name).ToArray(),
                SelectedIndex = Math.Max(0, Array.FindIndex(options, device => device.Id == microphoneOptions.DeviceId)) };
            var echo = new ToggleSwitch { Content = "Подавление эха", IsChecked = microphoneOptions.EchoCancellation,
                IsVisible = !OperatingSystem.IsAndroid() };
            var body = Column(noise, echo);
            if (microphones.Length > 0) body.Children.Add(Field("Микрофон", devices));
            body.Children.Add(Primary("Применить", () => Run(async () =>
            {
                microphoneOptions = new(noise.IsChecked == true, options[Math.Max(0, devices.SelectedIndex)].Id,
                    echo.IsChecked == true);
                await session.SetMicrophoneOptions(microphoneOptions);
                await preferences.Write("call-microphone", JsonSerializer.Serialize(microphoneOptions));
                CloseDialog();
            })));
            await ShowDialog("Настройки микрофона", body, 410);
        }
        SetMicIcon(microphone, false, 22);
        SetMicIcon(dockMic, false, 20);
        var dockState = Text("Подключение…", 13, "accentText", true);
        var dockSpeaker = new ContentControl();
        Guid? previousSpeaker = null;
        var hangUp = HangUpButton(() => sharing);
        var dockHangUp = HangUpButton(() => sharing);
        var joined = false;
        session.Changed += media =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(activeCall, session))
                    return;
                joined |= media.Connected;
                if (joined && !media.Connected)
                {
                    _ = Run(ExitCall);
                    return;
                }
                if (callVideoExpanded != media.Expanded)
                {
                    callVideoExpanded = media.Expanded;
                    HostedCallExpansionChanged?.Invoke(media.Expanded);
                    UpdateLayoutMode();
                }
                state.Text = media.Connected
                    ? $"В эфире · Участников: {media.Participants}"
                    : "Звонок завершён";
                sharing = media.Sharing;
                SetHangUpAction(hangUp, sharing);
                SetHangUpAction(dockHangUp, sharing);
                SetMicIcon(microphone, media.Microphone, 22);
                camera.Content = new MaterialIcon(
                    media.Camera ? "VideocamOutlined" : "VideocamOffOutlined",
                    22
                );
                SetMediaAction(microphone, media.Microphone ? "Выключить микрофон" : "Включить микрофон");
                SetMediaAction(camera, media.Camera ? "Выключить камеру" : "Включить камеру");
                SetMediaAction(screen, media.Sharing ? "Настройки демонстрации" : "Показать экран");
                dockState.Text = media.Connected ? "Связь подключена" : "Подключение…";
                if (previousSpeaker != media.SpeakerId)
                {
                    previousSpeaker = media.SpeakerId;
                    var person = conversationMembers.FirstOrDefault(member => member.UserId == previousSpeaker);
                    dockSpeaker.Content = previousSpeaker is { } speakerId
                        ? new Border { Child = UserAvatar(speakerId == profile?.Id ? DisplayName : person is null ? "Участник" : MemberName(person), speakerId,
                            speakerId == profile?.Id ? profile?.AvatarVersion : person?.AvatarVersion, 32), BorderBrush = Brushes.SeaGreen, BorderThickness = new Thickness(2),
                            CornerRadius = new CornerRadius(18) }
                        : null;
                }
                SetMicIcon(dockMic, media.Microphone, 20);
                dockCamera.Content = new MaterialIcon(media.Camera ? "VideocamOutlined" : "VideocamOffOutlined", 20);
                SetMediaAction(dockMic, media.Microphone ? "Выключить микрофон" : "Включить микрофон");
                SetMediaAction(dockCamera, media.Camera ? "Выключить камеру" : "Включить камеру");
                SetMediaAction(dockScreen, media.Sharing ? "Настройки демонстрации" : "Показать экран");
            });
        var displayTitle = callChat?.Type == "direct" ? callChat.Name : call.Title;
        var title = EmbeddedCall ? Column(state) : Column(Text(displayTitle, 18, strong: true), state);
        title.Spacing = 2;
        var heading = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
            Margin = EmbeddedCall ? new Thickness(8, 2) : new Thickness(20, 16),
        };
        Grid.SetColumn(title, 1);
        heading.Children.Add(title);
        if (!EmbeddedCall)
        {
            var minimize = IconButton("CloseFullscreen", "Свернуть звонок", MinimizeCall, compact: true);
            ConfigureCallButton(minimize);
            heading.Children.Add(minimize);
        }
        else Grid.SetColumnSpan(title, 2);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        callHeader = Surface(heading, "panel");
        layout.Children.Add(callHeader);
        callContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,0"),
            Margin = new Thickness(20, 16),
        };
        callVideoPanel = Surface(session.View, "background");
        callContent.Children.Add(callVideoPanel);
        callContent.SizeChanged += (_, _) => UpdateCallLayout();
        callMembersPanel = Surface(new ScrollViewer(), "panel", radius: 12);
        callContent.Children.Add(callMembersPanel);
        callDiscussionChat = callChat?.Type == "room" ? callChat.DiscussionChannelId : call.ChatId;
        callDiscussionOpen = null;
        callDiscussion = new StackPanel { Spacing = 2 };
        var discussionInput = Input("Написать сообщение…");
        discussionInput.Classes.Add("composer");
        discussionInput.AcceptsReturn = true;
        discussionInput.MaxHeight = 140;
        var discussionFiles = new List<FileInfoDto>();
        var discussionDrafts = new StackPanel { Spacing = 4 };
        var sendingDiscussion = false;
        SendMessageRequest? retryDiscussion = null;
        Guid? retryDiscussionChat = null;
        Button? discussionSend = null;
        void UpdateDiscussionSend()
        {
            if (discussionSend is not null)
                discussionSend.IsEnabled = !sendingDiscussion &&
                    (discussionFiles.Count > 0 || !string.IsNullOrWhiteSpace(discussionInput.Text));
        }
        async Task SendDiscussion()
        {
            var draft = discussionInput.Text;
            var value = draft?.Trim() ?? "";
            if (sendingDiscussion || (value.Length == 0 && discussionFiles.Count == 0) ||
                callDiscussionChat is not { } chatId || profile is not { } author || callDiscussion is not { } panel)
                return;
            sendingDiscussion = true;
            UpdateDiscussionSend();
            var files = discussionFiles.ToArray();
            var ids = files.Select(file => file.Id).ToArray();
            var request = retryDiscussionChat == chatId && retryDiscussion is { } retry &&
                retry.Text == value && retry.AttachmentIds.SequenceEqual(ids)
                ? retry
                : new SendMessageRequest { Text = value, AttachmentIds = ids, ClientOperationId = Guid.NewGuid() };
            retryDiscussion = request;
            retryDiscussionChat = chatId;
            var operation = request.ClientOperationId;
            var optimistic = new ChatMessage
            {
                Id = operation,
                ClientOperationId = operation,
                ChatId = chatId,
                SenderId = author.Id,
                SenderName = DisplayName,
                AvatarVersion = author.AvatarVersion,
                Text = value,
                SentAtUtc = DateTime.UtcNow,
                Attachments = files,
            };
            outgoingMessages[operation] = optimistic;
            panel.Children.Add(CreateMessageRow(optimistic, compact: true, pending: true));
            try
            {
                try
                {
                    var response = await source.Post<JsonElement>($"api/chats/{chatId}/messages", request);
                    optimistic.Id = response.GetProperty("id").GetGuid();
                }
                catch
                {
                    if (outgoingMessages.Remove(operation))
                    {
                        var pending = panel.Children.OfType<Border>().FirstOrDefault(row => ReferenceEquals(row.Tag, optimistic));
                        if (pending is not null) panel.Children.Remove(pending);
                        throw;
                    }
                }
                retryDiscussion = null;
                retryDiscussionChat = null;
                if (callDiscussion != panel || callDiscussionChat != chatId) return;
                discussionFiles.Clear();
                discussionDrafts.Children.Clear();
                if (discussionInput.Text == draft) discussionInput.Text = "";
                await RefreshCallDiscussion();
            }
            finally
            {
                sendingDiscussion = false;
                UpdateDiscussionSend();
            }
        }

        var editor = BuildMessageComposer(discussionInput, () => Run(async () =>
        {
            if (TopLevel.GetTopLevel(this) is not { } top) return;
            foreach (var file in await top.StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = true }))
            {
                await using var stream = await file.OpenReadAsync();
                await AddDiscussionFile(stream, file.Name);
            }
        }), () => Run(SendDiscussion), out _, out var sendButton);
        discussionSend = sendButton;
        UpdateDiscussionSend();
        discussionInput.TextChanged += (_, _) => UpdateDiscussionSend();
        async Task AddDiscussionFile(Stream stream, string name)
        {
            if (sendingDiscussion || callDiscussionChat is not { } chatId) return;
            await AttachmentInput.UploadPhoto(stream, name, async (input, fileName) =>
            {
                var file = await source.Upload<FileInfoDto>($"api/chats/{chatId}/files", input, fileName);
                if (!ReferenceEquals(activeCall, session) || callDiscussionChat != chatId) return;
                discussionFiles.Add(file);
                var remove = IconButton("Close", $"Убрать {file.Name}", () =>
                {
                    if (!sendingDiscussion) discussionFiles.Remove(file);
                    return Task.CompletedTask;
                }, compact: true);
                var row = Row(Text(file.Name), remove);
                remove.Click += (_, _) =>
                {
                    if (sendingDiscussion) return;
                    discussionDrafts.Children.Remove(row);
                    UpdateDiscussionSend();
                };
                discussionDrafts.Children.Add(row);
                UpdateDiscussionSend();
            });
        }
        discussionInput.AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (args.Key != Avalonia.Input.Key.Enter || args.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift))
                return;
            args.Handled = true;
            await Run(SendDiscussion);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var discussionPanel = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 12,
            Margin = new Thickness(16),
        };
        var linkedChat = chats.FirstOrDefault(chat => chat.Id == callDiscussionChat);
        var discussionTitle = linkedChat?.Type == "channel" ? "# " + linkedChat.Name : "Чат звонка";
        callDiscussionTitle = Ellipsis(discussionTitle, 17, strong: true);
        discussionPanel.Children.Add(callDiscussionTitle);
        var discussionScroll = new ScrollViewer { Content = callDiscussion };
        Grid.SetRow(discussionScroll, 1);
        discussionPanel.Children.Add(discussionScroll);
        var discussionComposer = Column(discussionDrafts, editor);
        Grid.SetRow(discussionComposer, 2);
        discussionPanel.Children.Add(discussionComposer);
        AttachmentInput.Attach(discussionInput, discussionPanel, AddDiscussionFile, Run, serverInfo?.Policy.MaxUploadMb ?? 25,
            () => dialog is null && callDiscussionChat is not null && ReferenceEquals(activeCall, session));
        callChatPanel = Surface(discussionPanel, "panel", radius: 12);
        Grid.SetColumn(callChatPanel, 1);
        callContent.Children.Add(callChatPanel);
        Grid.SetRow(callContent, 1);
        layout.Children.Add(callContent);
        var controls = new WrapPanel
        {
            ItemSpacing = 12,
            LineSpacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        controls.Children.Add(microphone);
        controls.Children.Add(camera);
        controls.Children.Add(screen);
        controls.Children.Add(IconButton("SettingsOutlined", "Настройки микрофона",
            () => Run(ShowMicrophoneOptions), compact: true));
        if (callChat?.Type != "direct")
            controls.Children.Add(
                IconButton(
                    "PeopleOutlined", "Участники",
                    () => Run(() => ToggleCallMembers(call)), compact: true
                )
            );
        callDiscussionButton = IconButton("ChatBubbleOutlineOutlined", "Обсуждение", ToggleCallDiscussion, compact: true);
        controls.Children.Add(callDiscussionButton);
        controls.Children.Add(hangUp);
        foreach (var button in controls.Children.OfType<Button>()
            .Concat(controls.Children.OfType<Panel>().SelectMany(panel => panel.Children.OfType<Button>())))
            ConfigureCallButton(button);
        var footer = Column(controls, notice);
        footer.Spacing = 4;
        callFooter = Surface(footer, "chrome", EmbeddedCall ? new Thickness(4) : new Thickness(16));
        Grid.SetRow(callFooter, 2);
        layout.Children.Add(callFooter);
        if (inlineCallChat is not null && !OperatingSystem.IsBrowser())
        {
            var footerSurface = callFooter;
            layout.SizeChanged += (_, args) =>
            {
                var overlayControls = args.NewSize.Height < 320;
                layout.RowDefinitions[2].Height = overlayControls ? new GridLength(0) : GridLength.Auto;
                Grid.SetRow(footerSurface, overlayControls ? 1 : 2);
                footerSurface.VerticalAlignment = overlayControls ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
            };
        }
        callOverlay = Surface(layout, "background");
        callOverlay.ZIndex = 10;
        CloseDialog();
        if (inlineCallChat is null) root.Children.Add(callOverlay);
        else workspaceView.SetInlineCall(callOverlay);
        var resume = Button("Развернуть звонок", () => Run(() => ShowCall(callId)));
        var caption = Column(dockState, Ellipsis(displayTitle, 12, "muted"));
        caption.Spacing = 2;
        resume.Content = Row(new MaterialIcon("OpenInFull", 18), dockSpeaker, caption);
        resume.Classes.Add("quiet");
        resume.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        resume.Padding = new Thickness(4, 3);
        var dockHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        dockHeader.Children.Add(resume);
        Grid.SetColumn(dockHangUp, 2);
        dockHeader.Children.Add(dockHangUp);
        foreach (var button in new[] { dockMic, dockCamera, dockScreen, dockHangUp, resume }) ConfigureCallButton(button);
        var dockControls = Row(dockMic, dockCamera, dockScreen);
        dockControls.Spacing = 4;
        var dockMenu = IconButton("MoreHoriz", "Управление звонком", () => Task.CompletedTask, compact: true);
        ConfigureCallButton(dockMenu);
        dockMenu.Flyout = new Flyout { Content = dockControls };
        Grid.SetColumn(dockMenu, 1);
        dockHeader.Children.Add(dockMenu);
        var dock = Column(dockHeader);
        dock.Spacing = 4;
        minimizedCallBar = Surface(dock, "chrome", new Thickness(10, 6));
        minimizedCallBar.SizeChanged += (_, args) =>
        {
            var compactDock = args.NewSize.Width < 180;
            caption.IsVisible = !compactDock;
            dockSpeaker.IsVisible = !compactDock;
            dockHeader.ColumnDefinitions = new ColumnDefinitions(compactDock ? "*" : "*,Auto,Auto");
            dockHeader.RowDefinitions = new RowDefinitions(compactDock ? "Auto,Auto,Auto" : "Auto");
            Grid.SetColumn(dockMenu, compactDock ? 0 : 1);
            Grid.SetColumn(dockHangUp, compactDock ? 0 : 2);
            Grid.SetRow(dockMenu, compactDock ? 1 : 0);
            Grid.SetRow(dockHangUp, compactDock ? 2 : 0);
        };
        UpdateCallLayout();
        try
        {
            await session.Join(call);
            if (activeCall != session) return;
            await session.SetMicrophoneOptions(microphoneOptions);
            await RefreshCallDiscussion();
        }
        catch
        {
            await LeaveCall();
            throw;
        }
    }

    private static void ConfigureCallButton(Button button)
    {
        button.Classes.Add("call-control");
        if (OperatingSystem.IsAndroid()) ToolTip.SetTip(button, null);
    }

    private Button HangUpButton(Func<bool> isSharing)
    {
        var button = IconButton("CallEnd", "Выйти из звонка", () => Run(() =>
            activeCall is { } session && isSharing() ? session.ToggleScreen() : ExitCall()), compact: true);
        SetHangUpAction(button, false);
        button.Classes.Add("danger");
        return button;
    }

    private static void SetHangUpAction(Button button, bool sharing)
    {
        button.Content = new MaterialIcon(sharing ? "StopScreenShareOutlined" : "CallEnd", 20, Brushes.White);
        SetMediaAction(button, sharing ? "Остановить показ" : "Выйти из звонка");
    }

    private void UpdateCallLayout()
    {
        if (callContent is null || callChatPanel is null || callMembersPanel is null || callVideoPanel is null ||
            callHeader is null || callFooter is null)
            return;
        var inline = inlineCallChat is not null;
        var wide = inline || EmbeddedCall ? callContent.Bounds.Width >= 660 : Bounds.Width >= 900;
        var hasDiscussion = callDiscussionChat is not null &&
            (!inline || callVideoExpanded || wide && workspaceView.InlineCallUsesSideChat);
        if (callDiscussionButton is not null) callDiscussionButton.IsVisible = hasDiscussion;
        callHeader.IsVisible = !callVideoExpanded;
        callFooter.IsVisible = true;
        var defaultDiscussion = wide && (!EmbeddedCall || callVideoExpanded || callContent.Bounds.Height >= 380);
        var showDiscussion = hasDiscussion && !callMembersOpen && (callDiscussionOpen ?? defaultDiscussion);
        callContent.ColumnDefinitions[1].Width = new GridLength(wide && (showDiscussion || callMembersOpen) ? 320 : 0);
        callContent.ColumnSpacing = wide && (showDiscussion || callMembersOpen) ? 20 : 0;
        callChatPanel.IsVisible = showDiscussion;
        Grid.SetColumn(callChatPanel, wide ? 1 : 0);
        callVideoPanel.IsVisible = dialog is null && (wide || !callMembersOpen && !showDiscussion);
        callMembersPanel.IsVisible = callMembersOpen;
        Grid.SetColumn(callMembersPanel, wide ? 1 : 0);
        callContent.Margin = callVideoExpanded ? default :
            EmbeddedCall ? new Thickness(4) : new Thickness(Bounds.Width < 760 ? 8 : 16, 8);
    }

    private void UpdateInlineCallPresentation()
    {
        if (inlineCallChat is not { } id || callOverlay is null) return;
        var visible = !callMinimized && showConversation && selectedChat?.Id == id &&
            navigationSection != "Профиль" && !workspaceView.Activity.IsVisible;
        callOverlay.IsVisible = visible;
        if (hostedCallView is not null) hostedCallView.IsVisible = visible && dialog is null;
        if (activeCall is not null) activeCall.View.IsVisible = visible;
        workspaceView.SetCallDock(visible ? null : minimizedCallBar);
        workspaceView.SetInlineCallPresentation(visible, visible && callVideoExpanded);
        RefreshLessonBanner();
    }

    private Task ToggleCallDiscussion()
    {
        if (callMembersOpen)
        {
            callMembersOpen = false;
            callDiscussionOpen = true;
        }
        else
            callDiscussionOpen = callChatPanel?.IsVisible != true;
        UpdateCallLayout();
        return Task.CompletedTask;
    }

    private Task MinimizeCall()
    {
        callMinimized = true;
        if (callOverlay is not null)
            callOverlay.IsVisible = false;
        if (activeCall is not null)
            activeCall.View.IsVisible = false;
        workspaceView.SetCallDock(minimizedCallBar);
        UpdateLayoutMode();
        return Task.CompletedTask;
    }

    private void UpdateCallDiscussionChannel()
    {
        var call = availableCalls.FirstOrDefault(item => item.Id == activeCallId);
        var room = call is not null ? chats.FirstOrDefault(chat => chat.Id == call.ChatId) : null;
        if (room is not { Type: "room" } || room.DiscussionChannelId == callDiscussionChat)
            return;

        callDiscussionChat = room.DiscussionChannelId;
        if (callDiscussionTitle is not null)
            callDiscussionTitle.Text = "# " + chats.FirstOrDefault(chat => chat.Id == callDiscussionChat)?.Name;
        if (callDiscussionButton is not null)
            callDiscussionButton.IsVisible = callDiscussionChat is not null;
        callDiscussion?.Children.Clear();
        UpdateCallLayout();
    }

    private async Task RefreshCallDiscussion()
    {
        if (client is null || callDiscussionChat is not { } chatId || callDiscussion is null)
            return;
        var panel = callDiscussion;
        try
        {
            var history = await client.Get<ChatMessage[]>($"api/chats/{chatId}/messages");
            if (callDiscussion != panel || callDiscussionChat != chatId)
                return;
            ReconcileOutgoingMessages(history);
            var messages = history.ToList();
            AppendOutgoingMessages(messages, chatId);
            panel.Children.Clear();
            ChatMessage? previous = null;
            foreach (var message in messages.OrderBy(message => message.SentAtUtc).TakeLast(20))
            {
                var grouped = CanGroupMessages(previous, message);
                var entry = CreateMessageRow(message, grouped, compact: true, pending: message.Id == message.ClientOperationId);
                if (!grouped && previous is not null) entry.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(entry);
                previous = message;
            }
            if (messages.Count == 0)
                panel.Children.Add(
                    Text("Сообщения участникам звонка появятся здесь.", 13, "muted")
                );
        }
        catch (HttpRequestException error) when (error.StatusCode is
            System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound)
        {
            if (callDiscussion != panel || callDiscussionChat != chatId)
                return;
            panel.Children.Clear();
            callDiscussionChat = null;
            if (callDiscussionButton is not null)
                callDiscussionButton.IsVisible = false;
            UpdateCallLayout();
        }
        catch (HttpRequestException)
        {
            if (callDiscussion == panel && callDiscussionChat == chatId)
            {
                panel.Children.Clear();
                panel.Children.Add(
                    Text(
                        "Не удалось загрузить обсуждение. Сам звонок продолжает работать.",
                        12,
                        "muted"
                    )
                );
            }
        }
    }

    private async Task ExitCall()
    {
        try { await LeaveCall(); }
        finally { closeHostedCall?.Invoke(); }
    }

    private async Task LeaveCall()
    {
        var session = activeCall;
        var overlay = callOverlay;
        activeCall = null;
        activeCallId = null;
        callOverlay = null;
        hostedCallView = null;
        callContent = null;
        callHeader = null;
        callFooter = null;
        callVideoPanel = null;
        callChatPanel = null;
        callMembersPanel = null;
        callMembersOpen = false;
        callVideoExpanded = false;
        callDiscussionOpen = null;
        callDiscussionTitle = null;
        callDiscussionButton = null;
        callDiscussion = null;
        callDiscussionChat = null;
        if (overlay is not null && workspaceView.HasInlineCall(overlay)) workspaceView.SetInlineCall(null);
        else if (overlay is not null) root.Children.Remove(overlay);
        inlineCallChat = null;
        callMinimized = false;
        if (minimizedCallBar is not null)
        {
            workspaceView.SetCallDock(null);
            minimizedCallBar = null;
            UpdateLayoutMode();
        }
        if (session is not null)
            await session.DisposeAsync();
    }

    private async Task ToggleCallMembers(CallInfo call)
    {
        callMembersOpen = !callMembersOpen;
        UpdateCallLayout();
        if (callMembersOpen)
            await LoadCallMembers(call);
    }

    private async Task LoadCallMembers(CallInfo call)
    {
        if (client is not { } source || callMembersPanel?.Child is not ScrollViewer scroll)
            return;
        var members = await source.Get<CallMemberInfo[]>($"api/calls/{call.Id}/members");
        if (client != source || activeCallId != call.Id || callMembersPanel?.Child != scroll)
            return;

        var chat = chats.FirstOrDefault(chat => chat.Id == call.ChatId);
        var canModerate = chat is { Type: not "direct" } && CanManageChat(chat);
        var list = new StackPanel { Spacing = 8, Margin = new Thickness(12) };
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var heading = Text($"Участники звонка · {members.Length}", 16, strong: true);
        heading.VerticalAlignment = VerticalAlignment.Center;
        title.Children.Add(heading);
        var close = IconButton(
            "Close", "Закрыть список участников звонка",
            () => Run(() => ToggleCallMembers(call)), compact: true
        );
        Grid.SetColumn(close, 1);
        title.Children.Add(close);
        list.Children.Add(title);
        foreach (var member in members)
        {
            var userId = member.UserId;
            var name = member.Name;
            var item = PersonIdentity(name, userId, member.AvatarVersion);
            if (!canModerate || userId == profile?.Id)
            {
                list.Children.Add(Surface(item, "panel", new Thickness(6, 5)));
                continue;
            }

            var muted = member.Muted;
            var share = member.CanShare;
            async Task Moderate(string action)
            {
                await source.Mutate($"api/calls/{call.Id}/members/{userId}/{action}", HttpMethod.Post);
                await LoadCallMembers(call);
            }
            var menu = new ContextMenu();
            AddMemberAction(menu, muted ? "Разрешить говорить" : "Запретить говорить",
                () => Moderate(muted ? "allow-mic" : "mute"));
            AddMemberAction(menu, share ? "Запретить показ экрана" : "Разрешить показ экрана",
                () => Moderate(share ? "deny-share" : "allow-share"));
            AddMemberAction(menu, "Исключить из звонка", () => Moderate("remove"), destructive: true);
            var button = Button($"Действия: {name}", () => Task.CompletedTask);
            button.Classes.Add("quiet");
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Content = item;
            button.Click += (_, _) => menu.Open(button);
            AttachContextMenu(button, menu);
            list.Children.Add(button);
        }
        scroll.Content = list;
    }
}
