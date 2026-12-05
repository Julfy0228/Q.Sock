using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Plugins;
using Q.Sock.UI.Views;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private TextBlock? conversationHeaderTitle;
    private long memberRequest;
    private Button? conversationBack;
    private Button? sendMessageButton;
    private Button? attachFileButton;
    private Border? conversationLesson;
    private readonly StackPanel attachmentList = new() { Spacing = 8 };
    private readonly Grid editingBanner = new()
    {
        IsVisible = false,
        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
        ColumnSpacing = 8,
    };
    private ChatMessage? editedMessage;
    private string? draftBeforeEdit;
    private readonly TextBlock composerNotice = Text("", 12, "muted");

    private void FocusChatComposer(Guid chatId)
    {
        if (selectedChat?.Id == chatId && dialog is null && messageInput.IsEffectivelyVisible &&
            (callOverlay?.IsVisible != true || inlineCallChat == chatId && !callVideoExpanded))
            messageInput.Focus();
    }

    private void BuildConversation(ChatInfo chat)
    {
        ResetMessageSearch();
        conversation.Children.Clear();
        Detach(messageScroll);
        Detach(messageInput);
        Detach(attachmentList);
        Detach(composerNotice);
        Detach(editingBanner);
        var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(16, 12),
        };
        conversationBack = IconButton(
            "ArrowBack",
            "Назад к чатам",
            () =>
            {
                ReturnToNavigation();
                return Task.CompletedTask;
            },
            compact: true
        );
        toolbar.Children.Add(conversationBack);
        conversationHeaderTitle = Ellipsis(
            chat.Type == "channel" ? "# " + chat.Name : chat.Name,
            24,
            strong: true
        );
        conversationHeaderTitle.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(conversationHeaderTitle, 1);
        toolbar.Children.Add(conversationHeaderTitle);
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (chat.Type is "direct" or "group")
            actions.Children.Add(IconButton("Call", "Звонок", () => Run(StartCall), compact: true));
        if (chat.Type != "direct")
            actions.Children.Add(IconButton("PeopleOutlined", "Участники", ToggleMembers, compact: true));
        if (chat.Type != "room")
            AddConversationSearch(chat, toolbar, actions);
        var pluginActions = PluginActions(ClientUiLocation.Chat);
        if (pluginActions.Count > 0 || chat is { Type: "room", CanManage: true })
            actions.Children.Add(ConversationMenu(pluginActions, chat));
        Grid.SetColumn(actions, 2);
        toolbar.Children.Add(actions);
        content.Children.Add(Surface(toolbar, "panel"));
        conversationLesson = new Border { Margin = new Thickness(28, 14, 28, 0) };
        Grid.SetRow(conversationLesson, 1);
        content.Children.Add(conversationLesson);
        if (chat.Type == "room")
        {
            sendMessageButton = null;
            attachFileButton = null;
            conversation.Children.Add(content);
            return;
        }
        var history = new Border { Background = Brushes.Transparent, Child = messageScroll };
        history.PointerPressed += (_, args) =>
        {
            if (args.Pointer.Type == PointerType.Mouse && args.GetCurrentPoint(history).Properties.IsLeftButtonPressed &&
                args.KeyModifiers == KeyModifiers.None &&
                args.Source is Control source && !messageList.Children.Any(row => row.IsPointerOver) &&
                source is not Avalonia.Controls.Primitives.Thumb)
                FocusChatComposer(chat.Id);
        };
        Grid.SetRow(history, 2);
        content.Children.Add(history);
        var composer = BuildMessageComposer(messageInput, () => Run(UploadFile), () => Run(SendMessage),
            out var attachmentButton, out var sendButton);
        attachFileButton = attachmentButton;
        sendMessageButton = sendButton;
        var footer = Column(editingBanner, attachmentList, composerNotice, composer);
        footer.Spacing = 8;
        var composerSurface = Surface(footer, "chrome", new Thickness(8, 6));
        Grid.SetRow(composerSurface, 3);
        content.Children.Add(composerSurface);
        conversation.Children.Add(content);
        AttachmentInput.Attach(messageInput, content, (stream, name) => AddChatFile(chat.Id, stream, name),
            Run, serverInfo?.Policy.MaxUploadMb ?? 25,
            () => dialog is null && (callOverlay?.IsVisible != true || inlineCallChat == chat.Id));
        RefreshAttachments();
    }

    private static Grid BuildMessageComposer(TextBox text, Func<Task> attach, Func<Task> send,
        out Button attachmentButton, out Button sendButton)
    {
        var composer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,40"),
            ColumnSpacing = 8,
        };
        var input = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("40,*"),
            ColumnSpacing = 4,
        };
        attachmentButton = IconButton("AttachFile", "Прикрепить файл", attach, compact: true);
        attachmentButton.VerticalAlignment = VerticalAlignment.Bottom;
        input.Children.Add(attachmentButton);
        text.VerticalContentAlignment = VerticalAlignment.Center;
        Grid.SetColumn(text, 1);
        input.Children.Add(text);
        composer.Children.Add(Surface(input, "surface", new Thickness(2, 0), 8));
        sendButton = IconButton("SendOutlined", "Отправить сообщение", send, compact: true);
        sendButton.Classes.Add("primary");
        sendButton.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(sendButton, 1);
        composer.Children.Add(sendButton);
        return composer;
    }

    private Button ConversationMenu(IReadOnlyList<ClientUiAction> actions, ChatInfo chat)
    {
        var button = IconButton(
            "MoreHoriz",
            "Действия с чатом",
            () => Task.CompletedTask,
            compact: true
        );
        var menu = new ContextMenu();
        foreach (var action in actions)
            AddMemberAction(menu, action.Title, action.Execute, icon: action.Icon);
        if (chat is { Type: "room", CanManage: true })
            AddMemberAction(menu, "Канал обсуждения", () => ShowRoomDiscussion(chat), icon: "ChatBubbleOutlineOutlined");
        AttachContextMenu(button, menu);
        button.Click += (_, _) => menu.Open(button);
        return button;
    }

    private async Task LoadConversationMembers()
    {
        if (client is not { } source || selectedChat is not { } chat)
            return;
        var request = ++memberRequest;
        var members = await source.Get<MemberInfo[]>($"api/chats/{chat.Id}/members");
        if (client != source || selectedChat?.Id != chat.Id || request != memberRequest)
            return;
        await EnrichSpaceMembers(members);
        if (client != source || selectedChat?.Id != chat.Id || request != memberRequest)
            return;
        conversationMembers = members;
        if (chat.Type != "direct")
            BuildMemberPanel(source, chat, members);
        UpdateComposer();
    }

    private async Task EnrichSpaceMembers(MemberInfo[] members)
    {
        foreach (var extension in clientPlugins.Values.ToArray())
        {
            try
            {
                await extension.EnrichMembers(PluginContext(), members);
            }
            catch (Exception exception)
            {
                ClientDiagnostics.Record("Member enrichment", exception);
                pluginError = "Не удалось обновить данные участников.";
            }
        }
    }

    private async Task ToggleMembers()
    {
        if (Bounds.Width >= WorkspaceView.WideLayoutWidth)
        {
            var visible = WorkspaceView.ShowsMembers(Bounds.Width, workspaceView.Panels.MembersVisible);
            workspaceView.Panels = workspaceView.Panels with { MembersVisible = !visible };
            UpdateLayoutMode();
            await SavePanelPreferences();
            return;
        }
        membersOpen = !WorkspaceView.ShowsMembers(Bounds.Width, membersOpen);
        UpdateLayoutMode();
    }

    private void BuildMemberPanel(MessengerClient source, ChatInfo chat, MemberInfo[] members)
    {
        memberList.Children.Clear();
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var title = Text($"Участники · {members.Length}", 16, strong: true);
        title.VerticalAlignment = VerticalAlignment.Center;
        heading.Children.Add(title);
        var close = IconButton("Close", "Закрыть список участников", ToggleMembers, compact: true);
        Grid.SetColumn(close, 1);
        heading.Children.Add(close);
        memberList.Children.Add(heading);
        if (CanManageChat(chat) && !chat.Managed && chat.GuildId is null && chat.Type == "group")
            memberList.Children.Add(Button("Добавить участника", () => Run(() => AddChatMember(source, chat))));
        foreach (var section in MemberSections(members))
        {
            if (section.Key is not null)
                memberList.Children.Add(Text(section.Key, 13, "secondary", strong: true));
            foreach (var member in section)
                memberList.Children.Add(ChatMemberRow(source, chat, member));
        }
        if (chat.Managed)
            memberList.Children.Add(Text(ManagedDescription(), 12, "muted"));
    }

    private void RefreshLessonBanner()
    {
        if (conversationLesson is null || selectedChat is null)
            return;
        var chat = selectedChat;
        var call = availableCalls.FirstOrDefault(call =>
            call.Status == "live" && call.ChatId == chat.Id && chat.GuildId is null &&
            (call.Id != activeCallId || callOverlay?.IsVisible != true && minimizedCallBar is null)
        );
        conversationLesson.IsVisible = call is not null;
        conversationLesson.Child = call is null ? null : LessonCard(call);
    }

    private void UpdateComposer()
    {
        var member = conversationMembers.FirstOrDefault(member => member.UserId == profile?.Id);
        var canWrite = member?.CanWrite != false;
        if (sendMessageButton is not null)
            sendMessageButton.IsEnabled =
                canWrite
                && !sending
                && (!string.IsNullOrWhiteSpace(messageInput.Text) || editedMessage is null && attachments.Count > 0);
        if (attachFileButton is not null)
            attachFileButton.IsEnabled = editedMessage is null && canWrite && !sending;
        messageInput.IsReadOnly = !canWrite;
        composerNotice.Text = canWrite ? "" : "В этом чате вам доступно только чтение.";
        composerNotice.IsVisible = !canWrite;
    }

    private void RefreshAttachments()
    {
        attachmentList.Children.Clear();
        attachmentList.IsVisible = editedMessage is null && attachments.Count > 0;
        foreach (var file in attachments.ToArray())
        {
            var current = file;
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("24,*,40"),
                ColumnSpacing = 8,
            };
            row.Children.Add(
                new MaterialIcon("AttachFile", 20) { VerticalAlignment = VerticalAlignment.Center }
            );
            var name = Ellipsis(file.Name, 13);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            row.Children.Add(name);
            var remove = IconButton(
                "Close",
                $"Убрать {file.Name}",
                () =>
                {
                    attachments.Remove(current);
                    RefreshAttachments();
                    return Task.CompletedTask;
                },
                compact: true
            );
            Grid.SetColumn(remove, 2);
            row.Children.Add(remove);
            attachmentList.Children.Add(row);
        }
        UpdateComposer();
    }

    private static bool CanGroupMessages(ChatMessage? previous, ChatMessage message) =>
        previous is not null && previous.SenderId == message.SenderId &&
        DateTime.SpecifyKind(previous.SentAtUtc, DateTimeKind.Utc).ToLocalTime().Date ==
            DateTime.SpecifyKind(message.SentAtUtc, DateTimeKind.Utc).ToLocalTime().Date &&
        message.SentAtUtc - previous.SentAtUtc <= TimeSpan.FromMinutes(5);

    private Control CreateMessageRow(ChatMessage message, bool grouped = false, bool compact = false, bool pending = false)
    {
        var own = message.SenderId == profile?.Id;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("32,*,Auto"),
            ColumnSpacing = 10,
            Background = Brushes.Transparent,
        };
        var time = Text(
            DateTime.SpecifyKind(message.SentAtUtc, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm"),
            11,
            "muted"
        );
        var body = Column();
        body.Spacing = 4;
        var labels = new WrapPanel { ItemSpacing = 10 };
        if (grouped)
        {
            time.FontSize = 10;
            time.VerticalAlignment = VerticalAlignment.Top;
            time.HorizontalAlignment = HorizontalAlignment.Center;
            time.IsHitTestVisible = false;
            time.Classes.Add("continuation-time");
            grid.Children.Add(time);
        }
        else
        {
            var avatar = UserAvatar(message.SenderName, message.SenderId, message.AvatarVersion, 32);
            avatar.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(avatar);
            var name = Ellipsis(message.SenderName, 12, "secondary", true);
            if (message.SenderRoleColor is { } color && Color.TryParse(color, out var roleColor))
                name.Foreground = new SolidColorBrush(roleColor);
            labels.Children.Add(name);
            labels.Children.Add(time);
            body.Children.Add(labels);
        }
        MaterialIcon? inlineEdit = null;
        if (message.EditedAtUtc is not null)
        {
            var edited = new MaterialIcon("EditOutlined", 13);
            ToolTip.SetTip(edited, "Сообщение изменено");
            if (grouped)
            {
                edited.Margin = new Thickness(4, 0, 0, 0);
                edited.HorizontalAlignment = HorizontalAlignment.Left;
                inlineEdit = edited;
            }
            else
                labels.Children.Add(edited);
        }
        if (own && !grouped && !pending)
        {
            var receipt = new MaterialIcon(message.ReadCount > 0 ? "DoneAll" : "Check", 14);
            ToolTip.SetTip(receipt, message.ReadCount > 0 ? "Прочитано" : "Доставлено на сервер");
            labels.Children.Add(receipt);
        }

        body.VerticalAlignment = VerticalAlignment.Top;
        if (!string.IsNullOrWhiteSpace(message.Text))
        {
            var markdown = new MarkdownView(message.Text, id => Run(() => OpenLessonReminder(id)));
            if (inlineEdit is null)
                body.Children.Add(markdown);
            else
            {
                var content = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
                DockPanel.SetDock(inlineEdit, Dock.Right);
                inlineEdit.VerticalAlignment = VerticalAlignment.Center;
                content.Children.Add(inlineEdit);
                content.Children.Add(markdown);
                body.Children.Add(content);
            }
        }
        foreach (var file in message.Attachments)
            body.Children.Add(FileAttachment(file));
        if (inlineEdit is not null && string.IsNullOrWhiteSpace(message.Text))
            body.Children.Add(inlineEdit);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        var row = new Border
        {
            Child = grid,
            Padding = new Thickness(6, grouped ? 1 : 4),
            CornerRadius = new CornerRadius(8),
        };
        if (grouped)
            Avalonia.Automation.AutomationProperties.SetHelpText(row, $"Отправлено в {time.Text}");
        row.Classes.Add("message-row");
        row.Tag = message;
        if (pending)
        {
            row.Opacity = 0.6;
            return row;
        }
        if (selectedMessages.Contains(message.Id))
            row.Classes.Add("message-selected");
        if (!compact) AttachContextMenu(row, MessageMenu(message));
        if (compact)
        {
            Grid.SetColumnSpan(body, 2);
            return row;
        }

        var tools = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Classes = { "message-actions" },
            Spacing = 2,
        };
        if (own)
            tools.Children.Add(IconButton("EditOutlined", "Изменить", () => Run(() => EditMessage(message)), compact: true));
        if (CanDeleteMessage(message))
        {
            var remove = IconButton("DeleteOutlineOutlined", "Удалить", () => Run(() => DeleteMessage(message)), compact: true);
            if (remove.Content is Panel content && content.Children.FirstOrDefault() is MaterialIcon icon)
                icon.Bind(MaterialIcon.ForegroundProperty, new DynamicResourceExtension("dangerText"));
            tools.Children.Add(remove);
        }
        var side = Row();
        side.Spacing = 4;
        side.VerticalAlignment = VerticalAlignment.Top;
        if (tools.Children.Count > 0 && !OperatingSystem.IsAndroid())
        {
            foreach (var action in tools.Children.OfType<Button>())
            {
                action.MinHeight = 24;
                action.Height = 24;
                action.Width = 26;
            }
            side.Children.Add(tools);
        }
        if (side.Children.Count > 0)
        {
            Grid.SetColumn(side, 2);
            grid.Children.Add(side);
        }
        else
            Grid.SetColumnSpan(body, 2);
        return row;
    }

    private Control FileAttachment(FileInfoDto file)
    {
        if (client is { } source && file.Size <= 12 * 1024 * 1024 &&
            (AttachmentInput.IsPhoto(file.Name) || file.ContentType is "image/gif"))
        {
            var image = new Image { MaxWidth = 440, MaxHeight = 360, Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly };
            var picture = Button(file.Name, () => Run(() => PreviewAttachment(file, image.Source)));
            picture.Content = file.Name;
            picture.Classes.Add("attachment-preview");
            picture.HorizontalAlignment = HorizontalAlignment.Left;
            picture.HorizontalContentAlignment = HorizontalAlignment.Left;
            picture.Padding = new Thickness(0);
            ToolTip.SetTip(picture, "Открыть изображение");
            ClipAttachment(image, 10);
            _ = LoadAttachmentImage();
            return picture;

            async Task LoadAttachmentImage()
            {
                try
                {
                    using var bytes = new MemoryStream(await source.DownloadLimited($"api/files/{file.Id}", 12 * 1024 * 1024));
                    if (source != client) return;
                    image.Source = new Avalonia.Media.Imaging.Bitmap(bytes);
                    picture.Content = image;
                }
                catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or InvalidOperationException)
                {
                    ClientDiagnostics.Record("Attachment preview", error);
                }
            }
        }
        var language = file.Size <= 1024 * 1024 ? CodeSyntax.LanguageForFile(file.Name) : null;
        var preview = language is not null;
        var badge = Surface(
            new MaterialIcon(preview ? "Code" : "InsertDriveFileOutlined", 20),
            "accent", radius: 17
        );
        badge.Width = badge.Height = 34;
        badge.VerticalAlignment = VerticalAlignment.Center;
        badge.Child!.HorizontalAlignment = HorizontalAlignment.Center;
        badge.Child.VerticalAlignment = VerticalAlignment.Center;
        var description = Column(Ellipsis(file.Name, 14, strong: true), Text(FileSize(file.Size), 12, "muted"));
        description.Spacing = 2;
        description.VerticalAlignment = VerticalAlignment.Center;
        var main = Button(file.Name, () => Run(() => language is null ? PreviewAttachment(file) : PreviewCode(file, language)));
        main.Classes.Add("quiet");
        main.Padding = new Thickness(8, 6);
        main.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(main, "Открыть предпросмотр");

        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*"), ColumnSpacing = 10 };
        content.Children.Add(badge);
        Grid.SetColumn(description, 1);
        content.Children.Add(description);
        main.Content = content;

        var card = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MaxWidth = 440 };
        card.HorizontalAlignment = HorizontalAlignment.Left;
        card.Children.Add(main);
        if (preview)
        {
            var download = IconButton("Download", $"Скачать {file.Name}", () => Run(() => SaveFile(file)), compact: true);
            download.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(download, 1);
            card.Children.Add(download);
        }
        var surface = Surface(card, "panel", radius: 10);
        surface.HorizontalAlignment = HorizontalAlignment.Left;
        return surface;
    }

    private static void ClipAttachment(Image image, double radius)
    {
        void UpdateClip()
        {
            if (image.Source is not { Size: { Width: > 0, Height: > 0 } source } ||
                image.Bounds.Width <= 0 || image.Bounds.Height <= 0)
                return;
            var scale = Math.Min(1, Math.Min(image.Bounds.Width / source.Width, image.Bounds.Height / source.Height));
            var width = source.Width * scale;
            var height = source.Height * scale;
            var picture = new Rect((image.Bounds.Width - width) / 2, (image.Bounds.Height - height) / 2, width, height);
            var corner = Math.Min(radius, Math.Min(width, height) / 2);
            image.Clip = new RectangleGeometry(picture, corner, corner);
        }

        image.SizeChanged += (_, _) => UpdateClip();
        image.PropertyChanged += (_, change) =>
        {
            if (change.Property == Image.SourceProperty)
                UpdateClip();
        };
    }

    private Task PreviewAttachment(FileInfoDto file, IImage? source = null)
    {
        var preview = Column();
        if (source is not null)
        {
            var image = new Image { Source = source, MaxHeight = Math.Max(160, ContentViewport.Height - 220),
                Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            ClipAttachment(image, 12);
            preview.Children.Add(image);
        }
        preview.Children.Add(Text(FileSize(file.Size), 12, "muted"));
        preview.Children.Add(IconButton("FileDownloadOutlined", "Скачать", () => Run(() => SaveFile(file))));
        return ShowDialog(file.Name, preview, 960);
    }

    private static string FileSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Б",
        < 1024 * 1024 => $"{bytes / 1024d:0.#} КБ",
        _ => $"{bytes / (1024d * 1024):0.#} МБ",
    };

    private bool CanDeleteMessage(ChatMessage message) =>
        message.SenderId == profile?.Id ||
        chats.Any(chat => chat.Id == message.ChatId && chat.CanManage) || profile?.IsAdmin == true;

    private async Task DeleteMessage(ChatMessage message)
    {
        await client!.Mutate($"api/messages/{message.Id}", HttpMethod.Delete);
        await LoadMessages();
        if (callDiscussionChat == message.ChatId)
            await RefreshCallDiscussion();
    }

    private ContextMenu MessageMenu(ChatMessage message)
    {
        var menu = new ContextMenu();
        AddMemberAction(menu, "Выделить сообщение", () => SelectMessage(message), icon: "CheckCircleOutlineOutlined");
        AddMemberAction(menu, "Копировать текст", () => CopyMessages(message), icon: "ContentCopy");
        if (message.SenderId == profile?.Id)
            AddMemberAction(menu, "Изменить", () => EditMessage(message), icon: "EditOutlined");
        if (CanDeleteMessage(message))
            AddMemberAction(menu, "Удалить", () => DeleteMessage(message), destructive: true);
        return menu;
    }
}
