using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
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
    private Border? callVideoPanel;
    private Border? callChatPanel;
    private Border? callMembersPanel;
    private bool callMembersOpen;
    private bool? callDiscussionOpen;
    private TextBlock? callDiscussionTitle;
    private Button? callDiscussionButton;
    private StackPanel? callDiscussion;
    private Guid? callDiscussionChat;
    private bool openingCallView;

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

    private static void SetMediaAction(Button button, string label)
    {
        ToolTip.SetTip(button, label);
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
        if (activeCallId == callId && callOverlay is not null)
        {
            callOverlay.IsVisible = true;
            activeCall!.View.IsVisible = true;
            if (minimizedCallBar is not null)
                minimizedCallBar.IsVisible = false;
            return;
        }
        await LeaveCall();
        var call = await client!.Get<CallInfo>($"api/calls/{callId}");
        var notice = Text("", 12, "muted");
        var session = callPlatform!.Create(
            client,
            message => Dispatcher.UIThread.Post(() => notice.Text = message)
        );
        session.ApplyTheme(currentTheme);
        activeCall = session;
        activeCallId = callId;
        var state = Text("Подключение…", 12, "muted");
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
            () => Run(session.ToggleScreen),
            compact: true
        );
        var joined = false;
        session.Changed += media =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!ReferenceEquals(activeCall, session))
                    return;
                joined |= media.Connected;
                if (joined && !media.Connected)
                {
                    _ = Run(LeaveCall);
                    return;
                }
                state.Text = media.Connected
                    ? $"В эфире · Участников: {media.Participants}"
                    : "Звонок завершён";
                microphone.Content = new MaterialIcon(media.Microphone ? "Mic" : "MicOff", 22);
                camera.Content = new MaterialIcon(
                    media.Camera ? "VideocamOutlined" : "VideocamOffOutlined",
                    22
                );
                screen.Content = new MaterialIcon(
                    media.Sharing ? "StopScreenShareOutlined" : "ScreenShareOutlined",
                    22
                );
                SetMediaAction(microphone, media.Microphone ? "Выключить микрофон" : "Включить микрофон");
                SetMediaAction(camera, media.Camera ? "Выключить камеру" : "Включить камеру");
                SetMediaAction(screen, media.Sharing ? "Остановить показ" : "Показать экран");
            });
        var callChat = chats.FirstOrDefault(chat => chat.Id == call.ChatId);
        var displayTitle = callChat?.Type == "direct" ? callChat.Name : call.Title;
        var title = Column(Text(displayTitle, 18, strong: true), state);
        title.Spacing = 2;
        var heading = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 8,
            Margin = new Thickness(20, 16),
        };
        Grid.SetColumn(title, 1);
        heading.Children.Add(title);
        heading.Children.Add(IconButton("ArrowBack", "Свернуть звонок", MinimizeCall, compact: true));
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        layout.Children.Add(Surface(heading, "panel"));
        callContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,0"),
            Margin = new Thickness(20, 16),
        };
        callVideoPanel = Surface(session.View, "background");
        callContent.Children.Add(callVideoPanel);
        callMembersPanel = Surface(new ScrollViewer(), "panel", radius: 12);
        callContent.Children.Add(callMembersPanel);
        callDiscussionChat = callChat?.Type == "room" ? callChat.DiscussionChannelId : call.ChatId;
        callDiscussionOpen = null;
        callDiscussion = new StackPanel { Spacing = 18 };
        var discussionInput = Input("Написать сообщение…");
        discussionInput.Classes.Add("composer");
        var sendingDiscussion = false;
        async Task SendDiscussion()
        {
            var value = discussionInput.Text?.Trim();
            if (sendingDiscussion || string.IsNullOrEmpty(value) || callDiscussionChat is not { } chatId)
                return;
            sendingDiscussion = true;
            try
            {
                await client.Post<ChatMessage>(
                    $"api/chats/{chatId}/messages",
                    new SendMessageRequest { Text = value, ClientOperationId = Guid.NewGuid() }
                );
                discussionInput.Text = "";
                await RefreshCallDiscussion();
            }
            finally
            {
                sendingDiscussion = false;
            }
        }

        var discussionSend = IconButton("SendOutlined", "Отправить сообщение", () => Run(SendDiscussion), compact: true);
        discussionSend.Classes.Add("primary");
        discussionSend.IsEnabled = false;
        discussionInput.TextChanged += (_, _) =>
            discussionSend.IsEnabled = !string.IsNullOrWhiteSpace(discussionInput.Text);
        discussionInput.KeyDown += async (_, args) =>
        {
            if (args.Key != Avalonia.Input.Key.Enter)
                return;
            args.Handled = true;
            await Run(SendDiscussion);
        };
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
        var editor = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        editor.Children.Add(Surface(discussionInput, "surface", new Thickness(2, 0), 8));
        Grid.SetColumn(discussionSend, 1);
        editor.Children.Add(discussionSend);
        Grid.SetRow(editor, 2);
        discussionPanel.Children.Add(editor);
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
        if (callChat?.Type != "direct")
            controls.Children.Add(
                IconButton(
                    "PeopleOutlined", "Участники",
                    () => Run(() => ToggleCallMembers(call)), compact: true
                )
            );
        callDiscussionButton = IconButton("ChatBubbleOutlineOutlined", "Обсуждение", ToggleCallDiscussion, compact: true);
        callDiscussionButton.IsVisible = callDiscussionChat is not null;
        controls.Children.Add(callDiscussionButton);
        controls.Children.Add(
            CallEndControl(callId, client, callChat is not null && (CanManageChat(callChat) || callChat.Type == "direct"))
        );
        var footer = Column(controls, notice);
        footer.Spacing = 4;
        var footerSurface = Surface(footer, "chrome", new Thickness(16));
        Grid.SetRow(footerSurface, 2);
        layout.Children.Add(footerSurface);
        callOverlay = Surface(layout, "background");
        callOverlay.ZIndex = 10;
        CloseDialog();
        root.Children.Add(callOverlay);
        var resume = Button(displayTitle, () => Run(() => ShowCall(callId)));
        resume.Content = Ellipsis(displayTitle, 14, strong: true);
        var hangUp = IconButton("CallEnd", "Выйти из звонка", () => Run(LeaveCall), compact: true);
        hangUp.Classes.Add("danger");
        minimizedCallBar = Surface(Row(resume, hangUp), "chrome", new Thickness(6), 12);
        minimizedCallBar.Margin = new Thickness(12, 0, 12, Bounds.Width < 760 ? 76 : 12);
        minimizedCallBar.HorizontalAlignment = HorizontalAlignment.Center;
        minimizedCallBar.VerticalAlignment = VerticalAlignment.Bottom;
        minimizedCallBar.ZIndex = 9;
        minimizedCallBar.IsVisible = false;
        root.Children.Add(minimizedCallBar);
        UpdateCallLayout();
        try
        {
            await session.Join(call);
            await RefreshCallDiscussion();
        }
        catch
        {
            await LeaveCall();
            throw;
        }
    }

    private Control CallEndControl(Guid callId, Q.Sock.Core.MessengerClient source, bool canEnd)
    {
        var leave = IconButton("CallEnd", "Выйти из звонка", () => Run(LeaveCall), compact: true);
        leave.Classes.Add("danger");
        if (!canEnd)
            return leave;

        var menu = new ContextMenu();
        AddMemberAction(menu, "Завершить для всех", async () =>
        {
            await source.Mutate($"api/calls/{callId}/end", HttpMethod.Post);
            if (activeCallId == callId)
                await LeaveCall();
        }, destructive: true, icon: "CallEnd");
        var more = IconButton("MoreHoriz", "Варианты завершения звонка", () => Task.CompletedTask, compact: true);
        more.Click += (_, _) => menu.Open(more);
        AttachContextMenu(more, menu);
        var split = Row(leave, more);
        split.Spacing = 4;
        return split;
    }

    private void UpdateCallLayout()
    {
        if (callContent is null || callChatPanel is null || callMembersPanel is null || callVideoPanel is null)
            return;
        var wide = Bounds.Width >= 1100;
        var showDiscussion = callDiscussionChat is not null && !callMembersOpen && (callDiscussionOpen ?? wide);
        callContent.ColumnDefinitions[1].Width = new GridLength(wide && (showDiscussion || callMembersOpen) ? 320 : 0);
        callContent.ColumnSpacing = wide && (showDiscussion || callMembersOpen) ? 20 : 0;
        callChatPanel.IsVisible = showDiscussion;
        Grid.SetColumn(callChatPanel, wide ? 1 : 0);
        callVideoPanel.IsVisible = wide || !callMembersOpen && !showDiscussion;
        callMembersPanel.IsVisible = callMembersOpen;
        Grid.SetColumn(callMembersPanel, wide ? 1 : 0);
        callContent.Margin = new Thickness(Bounds.Width < 760 ? 12 : 20, 16);
    }

    private Task ToggleCallDiscussion()
    {
        if (callMembersOpen)
        {
            callMembersOpen = false;
            callDiscussionOpen = true;
        }
        else
            callDiscussionOpen = !(callDiscussionOpen ?? Bounds.Width >= 1100);
        UpdateCallLayout();
        return Task.CompletedTask;
    }

    private Task MinimizeCall()
    {
        if (callOverlay is not null)
            callOverlay.IsVisible = false;
        if (activeCall is not null)
            activeCall.View.IsVisible = false;
        if (minimizedCallBar is not null)
            minimizedCallBar.IsVisible = true;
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
            var messages = await client.Get<ChatMessage[]>($"api/chats/{chatId}/messages");
            if (callDiscussion != panel || callDiscussionChat != chatId)
                return;
            panel.Children.Clear();
            foreach (var message in messages.OrderBy(message => message.SentAtUtc).TakeLast(20))
            {
                var entry = Column(
                    PersonIdentity(message.SenderName, message.SenderId, message.AvatarVersion),
                    new MarkdownView(message.Text, id => Run(() => OpenLessonReminder(id)))
                );
                foreach (var file in message.Attachments)
                    entry.Children.Add(FileAttachment(file));
                panel.Children.Add(entry);
            }
            if (messages.Length == 0)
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

    private async Task LeaveCall()
    {
        var session = activeCall;
        var overlay = callOverlay;
        activeCall = null;
        activeCallId = null;
        callOverlay = null;
        callContent = null;
        callVideoPanel = null;
        callChatPanel = null;
        callMembersPanel = null;
        callMembersOpen = false;
        callDiscussionOpen = null;
        callDiscussionTitle = null;
        callDiscussionButton = null;
        callDiscussion = null;
        callDiscussionChat = null;
        if (overlay is not null)
            root.Children.Remove(overlay);
        if (minimizedCallBar is not null)
        {
            root.Children.Remove(minimizedCallBar);
            minimizedCallBar = null;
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
