using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Plugins;
using Q.Sock.UI.Views;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private Button? sidebarToggle;
    private Button? spaceBack;
    private readonly Dictionary<Guid, Guid> lastSpaceChannels = [];

    private void RebuildNavigation()
    {
        if (showingLogin)
            return;
        sidebarTitle.Text = selectedGuild is { } guildId
            ? guilds.FirstOrDefault(guild => guild.Id == guildId)?.Name ?? "Пространство"
            : navigationSection;
        sidebarTitle.IsVisible = true;
        workspaceView.SetActions(WorkspaceActions());
        spaceBack = selectedGuild is null ? null : IconButton("ArrowBack", "Все пространства",
            () => NavigateTo("Пространства"), compact: true);
        if (spaceBack is not null)
            spaceBack.IsVisible = Bounds.Width < 760;
        workspaceView.SetBackAction(spaceBack);
        railItems.Children.Clear();
        var home = Button("Личные и групповые чаты", () => NavigateTo("Чаты"));
        home.Content = new LogoMark { Width = 48, Height = 48 };
        home.Classes.Add("icon");
        home.Width = home.Height = 48;
        home.Padding = new Thickness(0);
        home.Margin = new Thickness(0, 0, 0, 4);
        home.Classes.Add("rail-entry");
        ToolTip.SetTip(home, "Личные сообщения");
        Avalonia.Automation.AutomationProperties.SetName(home, "Личные сообщения");
        railItems.Children.Add(home);
        AddUnreadChatShortcuts();
        foreach (var guild in guilds)
        {
            var current = guild;
            var button = Button(guild.Name, () => Run(() => NavigateToGuild(current)));
            var avatar = SpaceAvatar(guild);
            avatar.HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = avatar;
            button.Width = button.Height = 48;
            button.Padding = new Thickness(0);
            button.Classes.Add("icon");
            button.Classes.Add("rail-entry");
            AddScopeMenu(button, guildId: guild.Id);
            ToolTip.SetTip(button, guild.Name);
            railItems.Children.Add(button);
        }
        railItems.Children.Add(
            IconButton("Add", "Создать пространство", () => Run(CreateGuild), compact: true)
        );
        railItems.Children.Add(
            IconButton("CallOutlined", "Звонки", () => NavigateTo("Звонки"), compact: true)
        );
        var profileButton = IconButton("PersonOutlined", "Профиль", () => NavigateTo("Профиль"), compact: true);
        profileButton.Classes.Add("rail-entry");
        profileButton.Width = profileButton.Height = 48;
        if (profile is not null)
            profileButton.Content = UserAvatar(DisplayName, profile.Id, profile.AvatarVersion, 34);
        railItems.Children.Add(profileButton);
        sidebarToggle = IconButton(workspaceView.Panels.SidebarVisible ? "ArrowBack" : "ArrowForward",
            workspaceView.Panels.SidebarVisible ? "Скрыть левую панель" : "Показать левую панель",
            () => Run(ToggleSidebar), compact: true);
        sidebarToggle.IsVisible = Bounds.Width >= WorkspaceView.WideLayoutWidth && navigationSection != "Профиль" && selectedGuild is null;
        railItems.Children.Add(sidebarToggle);
        foreach (var action in PluginActions(ClientUiLocation.Sidebar))
            railItems.Children.Add(
                IconButton(action.Icon, action.Title, () => Run(action.Execute), compact: true)
            );
        foreach (var entry in railItems.Children.OfType<Button>())
        {
            entry.Width = entry.Height = 48;
            entry.Padding = new Thickness(0);
            if (!entry.Classes.Contains("rail-entry")) entry.Classes.Add("rail-entry");
        }
        BuildBottomNavigation();
        navigation.Children.Clear();
        if (!workspaceView.IsSidebarCompact && accountRepository is IAccountPersistenceStatus { SessionOnly: true })
            navigation.Children.Add(Text("Временный сеанс · вход не сохранён", 11, "muted"));
        var search = navigationSearch.Text?.Trim() ?? "";
        if (navigationSection == "Профиль")
        {
            BuildProfileNavigation();
            return;
        }
        if (navigationSection == "Звонки")
        {
            BuildCallsNavigation();
            return;
        }
        if (navigationSection == "Пространства" && selectedGuild is null)
        {
            foreach (
                var guild in guilds.Where(guild =>
                    guild.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                )
            )
            {
                var current = guild;
                var entry = NavigationCard(guild.Name,
                    guild.Managed ? "Управляется интеграцией" : "Пространство",
                    () => Run(() => NavigateToGuild(current)), guild.Name, guild.Id, AvatarKind.Space);
                AddScopeMenu(entry, guildId: guild.Id);
                navigation.Children.Add(entry);
            }
            if (!guilds.Any(guild => guild.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)))
                navigation.Children.Add(
                    EmptyList(
                        "Пространств пока нет",
                        "Создайте пространство кнопкой «+»."
                    )
                );
            return;
        }
        if (selectedGuild is not null)
        {
            var guild = guilds.FirstOrDefault(item => item.Id == selectedGuild);
            if (guild?.Managed == true && !workspaceView.IsSidebarCompact)
            {
                navigation.Children.Add(Text(ManagedDescription(), 12, "muted"));
                navigation.Children.Add(new Separator { Margin = new Thickness(0, 8) });
            }
        }
        var items = chats
            .Where(chat =>
                chat.GuildId == selectedGuild
                && (
                    chat.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                    || chat.LastMessagePreview.Contains(
                        search,
                        StringComparison.CurrentCultureIgnoreCase
                    )
                )
            )
            .OrderByDescending(chat => chat.LastMessageAt)
            .ThenBy(chat => chat.Name)
            .ToArray();
        foreach (var chat in items)
            navigation.Children.Add(ChatRow(chat));
        if (items.Length == 0 && !workspaceView.IsSidebarCompact)
            navigation.Children.Add(
                EmptyList(
                    search.Length > 0 ? "Ничего не найдено" : "Здесь пока тихо",
                    search.Length > 0
                        ? "Попробуйте другое название."
                        : selectedGuild is null ? "Нажмите «Новый чат» в правом верхнем углу." : "В пространстве пока нет каналов."
                )
            );
        if (selectedGuild is Guid currentGuildId)
        {
            if (guilds.Any(guild => guild.Id == currentGuildId && guild.CanManage && !guild.Managed))
                navigation.Children.Add(IconButton("Add", "Новый канал или комната", () => Run(CreateChat), compact: workspaceView.IsSidebarCompact));
            foreach (var action in PluginActions(ClientUiLocation.Workspace))
                navigation.Children.Add(
                    IconButton(action.Icon, action.Title, () => Run(action.Execute), compact: workspaceView.IsSidebarCompact)
                );
        }
    }

    private Task NavigateTo(string section)
    {
        if (workspaceView.Activity.IsVisible)
            CloseDialog();
        StopEditingMessage();
        navigationOffset = default;
        navigationSection = section;
        selectedGuild = null;
        selectedChat = null;
        showConversation = false;
        attachments.Clear();
        navigationSearchOpen = false;
        navigationSearch.Text = "";
        ShowEmptyConversation(
            section switch
            {
                "Профиль" => DisplayName,
                "Пространства" => "Выберите пространство",
                "Звонки" => "Выберите звонок",
                _ => "Выберите чат",
            },
            ""
        );
        RebuildNavigation();
        UpdateLayoutMode();
        return Task.CompletedTask;
    }

    private async Task NavigateToGuild(GuildInfo guild)
    {
        if (workspaceView.Activity.IsVisible)
            CloseDialog();
        StopEditingMessage();
        navigationOffset = default;
        navigationSection = "Пространства";
        selectedGuild = guild.Id;
        selectedChat = null;
        showConversation = false;
        attachments.Clear();
        navigationSearchOpen = false;
        navigationSearch.Text = "";
        ShowEmptyConversation(guild.Name, "Выберите текстовый канал или голосовую комнату.");
        RebuildNavigation();
        UpdateLayoutMode();
        if (Bounds.Width >= 760)
        {
            var lastChannel = lastSpaceChannels.GetValueOrDefault(guild.Id);
            var channel = chats
                .Where(chat => chat.GuildId == guild.Id && chat.Type == "channel")
                .OrderByDescending(chat => chat.Id == lastChannel)
                .ThenByDescending(chat => chat.Name == "Общий")
                .ThenBy(chat => chat.Name)
                .FirstOrDefault();
            if (channel is not null)
                await SelectChat(channel);
        }
    }

    private void BuildBottomNavigation()
    {
        bottomNavigation.Children.Clear();
        var sections = new[]
        {
            ("Чаты", "ChatBubbleOutlineOutlined"),
            ("Пространства", "GroupsOutlined"),
            ("Звонки", "CallOutlined"),
            ("Профиль", "PersonOutlined"),
        };
        for (var index = 0; index < sections.Length; index++)
        {
            var (name, icon) = sections[index];
            var active = navigationSection == name;
            Control tabIcon = name == "Профиль" && profile is not null
                ? UserAvatar(DisplayName, profile.Id, profile.AvatarVersion, 24)
                : new MaterialIcon(icon, 24);
            tabIcon.HorizontalAlignment = HorizontalAlignment.Center;
            var content = Column(tabIcon, Text(name, 11, active ? "text" : "muted", active));
            content.Spacing = 4;
            content.HorizontalAlignment = HorizontalAlignment.Center;
            var button = Button(name, () => NavigateTo(name));
            button.Content = content;
            button.Classes.Add("tab");
            button.MinHeight = 68;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.Padding = new Thickness(4, 8);
            Grid.SetColumn(button, index);
            bottomNavigation.Children.Add(button);
        }
    }

    private Control ChatRow(ChatInfo chat)
    {
        if (selectedGuild is not null)
            return ChannelRow(chat);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("42,*,Auto"),
            ColumnSpacing = 8,
        };
        grid.Children.Add(ChatAvatar(chat, 42));
        var preview = chat.LastMessagePreview.Replace('\n', ' ').Replace('\r', ' ');
        if (preview.Length == 0)
            preview =
                chat.Type == "room" ? "Голосовая комната"
                : chat.Managed ? "Канал"
                : "Начните общение";
        var names = Column(Ellipsis(chat.Name, 14, strong: true), Ellipsis(preview, 12, "muted"));
        names.Spacing = 3;
        names.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(names, 1);
        grid.Children.Add(names);
        var details = new StackPanel
        {
            Spacing = 5,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        details.Children.Add(Text(ChatTime(chat.LastMessageAt), 11, "muted"));
        if (chat.UnreadCount > 0)
            details.Children.Add(UnreadBadge(chat.UnreadCount));
        Grid.SetColumn(details, 2);
        grid.Children.Add(details);
        var button = Button(chat.Name, () => Run(() => SelectChat(chat)));
        button.Content = grid;
        button.Classes.Add("nav");
        if (selectedChat?.Id == chat.Id)
            button.Classes.Add("selected");
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        ToolTip.SetTip(button, chat.Name);
        AddScopeMenu(button, chat: chat);
        return button;
    }

    private Control ChatAvatar(ChatInfo chat, double size, bool interactive = true)
    {
        if (chat.DirectUserId is { } user)
            return UserAvatar(chat.Name, user, chat.AvatarVersion, size, interactive);
        if (chat.AvatarMembers.Length == 0) return Avatar(chat.Name, chat.Id, AvatarKind.Chat, size);
        var people = new Grid { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Center };
        var diameter = chat.AvatarMembers.Length == 1 ? size : chat.AvatarMembers.Length == 2 ? size * .72 : size * .62;
        for (var index = 0; index < chat.AvatarMembers.Length; index++)
        {
            var member = chat.AvatarMembers[index];
            var avatar = UserAvatar(member.Name, member.UserId, member.AvatarVersion, diameter, interactive, showPresence: false);
            avatar.HorizontalAlignment = index == 1 ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            avatar.VerticalAlignment = index == 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            if (index == 2) avatar.HorizontalAlignment = HorizontalAlignment.Center;
            people.Children.Add(avatar);
        }
        var members = chat.AvatarMembers.Select(member => member.UserId).ToArray();
        var presence = new Border
        {
            Tag = members, Width = 12, Height = 12, CornerRadius = new CornerRadius(6),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
        };
        people.Children.Add(presence);
        TrackPresence(presence, members);
        return people;
    }

    private void AddUnreadChatShortcuts()
    {
        foreach (var chat in chats.Where(chat => chat.GuildId is null && chat.UnreadCount > 0 && chat.Id != selectedChat?.Id)
            .OrderByDescending(chat => chat.LastMessageAt).Take(5))
        {
            var avatar = ChatAvatar(chat, 36, interactive: false);
            avatar.HorizontalAlignment = HorizontalAlignment.Center;
            avatar.VerticalAlignment = VerticalAlignment.Center;
            var badge = UnreadBadge(chat.UnreadCount);
            badge.VerticalAlignment = VerticalAlignment.Bottom;
            badge.IsHitTestVisible = false;
            var shortcut = Button(chat.Name, () => Run(async () =>
            {
                if (navigationSection != "Чаты" || selectedGuild is not null) await NavigateTo("Чаты");
                await SelectChat(chat);
            }));
            shortcut.Classes.Add("icon");
            shortcut.Content = new Grid { Width = 48, Height = 48, Children = { avatar, badge } };
            ToolTip.SetTip(shortcut, $"{chat.Name} · непрочитанных: {chat.UnreadCount}");
            railItems.Children.Add(shortcut);
        }
    }

    private static Border UnreadBadge(int count)
    {
        var label = Text(count > 99 ? "99+" : count.ToString(), 11);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var badge = Surface(label, "accent", new Thickness(4, 0), 11);
        badge.Height = 22;
        badge.MinWidth = 22;
        badge.HorizontalAlignment = HorizontalAlignment.Right;
        badge.VerticalAlignment = VerticalAlignment.Center;
        return badge;
    }

    private Control ChannelRow(ChatInfo chat)
    {
        if (workspaceView.IsSidebarCompact)
        {
            var compact = Button(chat.Name, () => Run(() =>
                chat.Type == "room" ? StartCallForChat(chat) : SelectChat(chat)));
            compact.Classes.Add("quiet");
            if (selectedChat?.Id == chat.Id) compact.Classes.Add("selected");
            compact.Padding = new Thickness(3);
            compact.HorizontalAlignment = HorizontalAlignment.Stretch;
            compact.HorizontalContentAlignment = HorizontalAlignment.Center;
            var initial = string.IsNullOrWhiteSpace(chat.Name) ? "?" :
                System.Globalization.StringInfo.GetNextTextElement(chat.Name.Trim()).ToUpperInvariant();
            var icon = new MaterialIcon(chat.Type == "room" ? "VolumeUpOutlined" : "Tag", 16);
            var contents = Row(icon, Text(initial, 13, strong: true));
            contents.Spacing = 3;
            var surface = new Grid { Children = { contents } };
            if (chat.UnreadCount > 0)
            {
                var badge = UnreadBadge(chat.UnreadCount);
                badge.VerticalAlignment = VerticalAlignment.Top;
                badge.Margin = new Thickness(0, -9, -12, 0);
                surface.Children.Add(badge);
            }
            compact.Content = surface;
            AddScopeMenu(compact, chat: chat);
            return compact;
        }
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("24,*,Auto"),
            ColumnSpacing = 10,
        };
        grid.Children.Add(
            new MaterialIcon(chat.Type == "room" ? "VolumeUpOutlined" : "Tag", 22)
            {
                VerticalAlignment = VerticalAlignment.Center,
            }
        );
        var name = Ellipsis(chat.Name, 14, "secondary");
        name.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (chat.UnreadCount > 0)
        {
            var badge = UnreadBadge(chat.UnreadCount);
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);
        }
        var button = Button(chat.Name, () => Run(() =>
            chat.Type == "room" ? StartCallForChat(chat) : SelectChat(chat)));
        button.Classes.Add("nav");
        button.MinHeight = 48;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Content = grid;
        AddScopeMenu(button, chat: chat);
        if (selectedChat?.Id == chat.Id)
            button.Classes.Add("selected");
        if (chat.Type != "room" || roomPresence.GetValueOrDefault(chat.Id) is not { Length: > 0 } members)
            return button;

        var channel = new StackPanel { Spacing = 2 };
        channel.Children.Add(button);
        var people = new StackPanel { Spacing = 4, Margin = new Thickness(30, 0, 8, 6) };
        foreach (var member in members.Take(5))
        {
            var avatar = UserAvatar(member.Name, member.UserId, member.AvatarVersion, 22);
            avatar.VerticalAlignment = VerticalAlignment.Center;
            var label = Ellipsis(member.Name, 13, "secondary");
            label.VerticalAlignment = VerticalAlignment.Center;
            var person = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*"), ColumnSpacing = 8 };
            person.Children.Add(avatar);
            Grid.SetColumn(label, 1);
            person.Children.Add(label);
            ToolTip.SetTip(person, member.Name);
            people.Children.Add(person);
        }
        if (members.Length > 5)
        {
            var rest = Text($"Ещё {members.Length - 5}", 12, "muted");
            ToolTip.SetTip(rest, string.Join(", ", members.Skip(5).Select(member => member.Name)));
            people.Children.Add(rest);
        }
        channel.Children.Add(people);
        return channel;
    }

    private static string ChatTime(DateTimeOffset? value)
    {
        if (value is null)
            return "";
        var local = value.Value.LocalDateTime;
        if (local.Date == DateTime.Today)
            return local.ToString("HH:mm");
        if (local.Date == DateTime.Today.AddDays(-1))
            return "Вчера";
        return local.ToString("dd.MM");
    }

    private static Button NavigationCard(
        string title,
        string subtitle,
        Func<Task> action,
        string initial,
        Guid identity,
        AvatarKind kind
    )
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("42,*"),
            ColumnSpacing = 12,
        };
        grid.Children.Add(Avatar(initial, identity, kind));
        var copy = Column(Text(title, 14, strong: true), Text(subtitle, 12, "muted"));
        copy.Spacing = 4;
        Grid.SetColumn(copy, 1);
        grid.Children.Add(copy);
        var button = Button(title, action);
        button.Content = grid;
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.Classes.Add("nav");
        return button;
    }

    private static Border EmptyList(
        string title,
        string subtitle
    ) =>
        Card(
            Column(
                Text(title, 16, strong: true),
                Text(subtitle, 12, "muted")
            )
        );

    private Border LessonCard(CallInfo call)
    {
        var chat = chats.FirstOrDefault(item => item.Id == call.ChatId);
        var card = Card(
            Column(
                Text(call.StartsAtUtc is null ? "Идёт звонок" : "Звонок начался", 16, strong: true),
                Text(call.Title, 13, "secondary"),
                Primary("Перейти к звонку", () => Run(() => OpenCall(call.Id)))
            )
        );
        card.Margin = new Thickness(0, 8);
        return card;
    }

    private void BuildProfileNavigation()
    {
        var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("58,*"), ColumnSpacing = 14 };
        identity.Children.Add(UserAvatar(DisplayName, profile!.Id, profile.AvatarVersion, 58));
        var details = Column(
            Text(DisplayName, 18, strong: true),
            Text($"@{profile.UserName}", 13, "accentPanelText"),
            Text($"Сервер · {client?.Server.Host}", 12, "muted")
        );
        details.Spacing = 4;
        details.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(details, 1);
        identity.Children.Add(details);
        navigation.Children.Add(Surface(identity, "surface", new Thickness(16), 12));
        var actions = new StackPanel { Spacing = 8 };
        actions.Children.Add(IconButton("AccountCircleOutlined", "Аватар", ShowAvatarSettings));
        if (notifications is not null)
            actions.Children.Add(IconButton("NotificationsOutlined", "Уведомления", ShowNotifications));
        actions.Children.Add(
            IconButton("Devices", "Устройства и сессии", () => Run(ShowDeviceSessions))
        );
        actions.Children.Add(
            IconButton("AdminPanelSettingsOutlined", "Двухфакторная аутентификация", ShowTwoFactorPreview)
        );
        actions.Children.Add(
            IconButton("PaletteOutlined", "Оформление", () => Run(ShowThemeEditor))
        );
        actions.Children.Add(
            IconButton("PeopleOutlined", "Люди и друзья", () => Run(ShowContacts))
        );
        if (browserOrigin is null)
            actions.Children.Add(
            IconButton("ExtensionOutlined", "Модули интерфейса", () => Run(ShowClientPlugins))
        );
        actions.Children.Add(
            IconButton("SettingsOutlined", "Настройки и аккаунты", () => Run(ShowSettings))
        );
        if (profile?.IsAdmin == true)
            actions.Children.Add(
                IconButton(
                    "AdminPanelSettingsOutlined",
                    "Управление сервером",
                    () => Run(ShowAdmin)
                )
            );
        foreach (var plugin in externalPlugins.Values.Where(plugin => plugin.Package.Slot is "action" or "workspace"))
            actions.Children.Add(Button(plugin.Package.Title, () => Run(() => OpenClientPlugin(plugin))));
        if (hideToTray is not null)
            actions.Children.Add(IconButton("ArrowDownward", "Свернуть в область уведомлений", () =>
            {
                hideToTray();
                return Task.CompletedTask;
            }));
        actions.Children.Add(IconButton("HelpOutlined", "Справка Q.Sock", ShowDocumentation));
        foreach (var button in actions.Children.OfType<Button>())
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
        navigation.Children.Add(actions);
    }

    private void BuildCallsNavigation()
    {
        if (availableCalls.Length == 0)
            navigation.Children.Add(
                EmptyList(
                    "Активных звонков нет",
                    "Начните звонок из чата или подключитесь к голосовой комнате."
                )
            );
        foreach (var call in availableCalls.OrderBy(call => call.StartsAtUtc))
        {
            var current = call;
            var schedule =
                call.Status == "live"
                    ? "В эфире · Присоединиться"
                    : $"{call.StartsAtUtc?.ToLocalTime():dd.MM.yyyy · HH:mm}";
            navigation.Children.Add(
                NavigationCard(
                    call.Title,
                    schedule,
                    () => Run(() => OpenCall(current.Id)),
                    call.Title,
                    call.ChatId,
                    AvatarKind.Chat
                )
            );
        }
    }
}
