using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private Task CreateGuild() =>
        ShowTextForm(
            "Новое пространство",
            "Название",
            "",
            async name =>
            {
                var source = client!;
                var form = dialog;
                var result = await source.Post<JsonElement>("api/guilds", new { name });
                var id = result.GetProperty("id").GetGuid();
                await AfterWorkspaceCreation(source, form, "Пространство создано", async () =>
                {
                    var updatedGuilds = await source.Get<GuildInfo[]>("api/guilds");
                    var updatedChats = await source.Get<ChatInfo[]>("api/chats");
                    if (client != source)
                        return;
                    guilds = updatedGuilds;
                    chats = updatedChats;
                    if (guilds.FirstOrDefault(guild => guild.Id == id) is { } guild)
                        await NavigateToGuild(guild);
                    else
                        RebuildNavigation();
                });
            }
        );

    private Task CreateChat() => selectedGuild is not null
        ? CreateTypedChat()
        : ShowDialog("Новый чат", Column(
            IconButton("PersonOutlined", "Личный чат", () => Run(() => CreateTypedChat("direct"))),
            IconButton("GroupsOutlined", "Групповой чат", () => Run(() => CreateTypedChat("group")))
        ));

    private sealed record DiscussionChoice(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private ComboBox DiscussionPicker(Guid? guildId, Guid? selected)
    {
        var options = new List<DiscussionChoice> { new(null, "Без канала обсуждения") };
        options.AddRange(chats.Where(channel => channel.GuildId == guildId && channel.Type == "channel")
            .OrderBy(channel => channel.Name)
            .Select(channel => new DiscussionChoice(channel.Id, "# " + channel.Name)));
        return new ComboBox
        {
            ItemsSource = options,
            SelectedItem = options.FirstOrDefault(option => option.Id == selected) ?? options[0],
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
    }

    private Task ShowRoomDiscussion(ChatInfo room)
    {
        var discussion = DiscussionPicker(room.GuildId, room.DiscussionChannelId);
        var source = client!;
        return ShowDialog("Канал обсуждения", Column(
            discussion,
            Primary("Сохранить", () => Run(async () =>
            {
                await source.Mutate($"api/chats/{room.Id}/discussion", HttpMethod.Put,
                    new RoomDiscussionRequest { DiscussionChannelId = ((DiscussionChoice?)discussion.SelectedItem)?.Id });
                if (client == source)
                {
                    CloseDialog();
                    await RefreshWorkspace();
                }
            }))
        ));
    }

    private async Task CreateTypedChat(string? chatType = null)
    {
        var guildId = selectedGuild;
        var name = Input("Название");
        Choice[] types = [
            new("channel", "Текстовый канал"),
            new("room", "Голосовая комната"),
        ];
        var type = new ComboBox
        {
            ItemsSource = types,
            SelectedIndex = 0,
            ItemTemplate = new FuncDataTemplate<Choice>((choice, _) =>
            {
                if (choice is null)
                    return null;
                var icon = new MaterialIcon(choice.Value == "room" ? "VolumeUpOutlined" : "Tag", 18);
                icon.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
                var label = Text(choice.Label);
                label.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
                var item = Row(icon, label);
                item.Spacing = 8;
                return item;
            }),
        };
        var discussion = DiscussionPicker(guildId, null);
        var discussionOptions = Column(Text("Канал для сообщений из звонка"), discussion);
        discussionOptions.IsVisible = false;
        type.SelectionChanged += (_, _) => discussionOptions.IsVisible = type.SelectedIndex == 1;
        var search = UserLookupInput();
        var choices = new StackPanel { Spacing = 6 };
        var known = new StackPanel { Spacing = 6 };
        var selected = new HashSet<Guid>();
        var source = client!;
        Control PersonChoice(Profile person)
        {
            var name = string.IsNullOrWhiteSpace(person.DisplayName) ? person.UserName : person.DisplayName;
            var identity = PersonIdentity(name, person.Id, person.AvatarVersion, "@" + person.UserName);
            if (chatType == "direct")
            {
                var entry = Button($"Открыть чат с {name}", () => Run(async () =>
                {
                    await WriteToMember(source, person.Id);
                }));
                entry.Content = identity;
                entry.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                entry.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                return entry;
            }
            var choice = new CheckBox { Content = identity, IsChecked = selected.Contains(person.Id), Tag = person.Id };
            Avalonia.Automation.AutomationProperties.SetName(choice, name + ", @" + person.UserName);
            choice.IsCheckedChanged += (_, _) =>
            {
                var changed = choice.IsChecked == true ? selected.Add(person.Id) : selected.Remove(person.Id);
                if (!changed)
                    return;
                foreach (var copy in known.Children.Concat(choices.Children).OfType<CheckBox>())
                    if (copy.Tag is Guid id && id == person.Id && !ReferenceEquals(copy, choice))
                        copy.IsChecked = choice.IsChecked;
            };
            return choice;
        }
        var find = Button(
            "Найти",
            () =>
                Run(async () =>
                {
                    choices.Children.Clear();
                    var people = await FindUsers(source, search.Text);
                    foreach (var person in people)
                        choices.Children.Add(PersonChoice(person));
                    if (choices.Children.Count == 0)
                        choices.Children.Add(Text(string.IsNullOrWhiteSpace(search.Text)
                            ? "Введите @логин пользователя."
                            : "Пользователь с таким логином не найден."));
                })
        );
        var form = new StackPanel { Spacing = 12 };
        if (guildId is not null)
            form.Children.Add(type);
        if (chatType != "direct")
        {
            form.Children.Add(Text("Название"));
            form.Children.Add(name);
        }
        if (guildId is null)
        {
            form.Children.Add(Text("Логин участника"));
            form.Children.Add(search);
            form.Children.Add(find);
            form.Children.Add(choices);
            var contacts = await source.Get<Profile[]>("api/users/contacts");
            if (contacts.Length > 0)
            {
                form.Children.Add(Text("Контакты из личных чатов", 14, "accentText"));
                foreach (var person in contacts)
                    known.Children.Add(PersonChoice(person));
                form.Children.Add(known);
            }
        }
        if (guildId is not null)
            form.Children.Add(discussionOptions);
        if (chatType != "direct")
        {
            var create = SubmitName(name, "Создать", chatName => CreateAndOpenChat(source, new CreateChat
            {
                Type = chatType ?? ((Choice)type.SelectedItem!).Value,
                Name = chatName,
                GuildId = guildId,
                DiscussionChannelId = type.SelectedIndex == 1
                    ? ((DiscussionChoice?)discussion.SelectedItem)?.Id : null,
                UserIds = selected.ToArray(),
            }));
            create.Classes.Add("primary");
            form.Children.Add(create);
        }
        await ShowDialog(chatType switch
        {
            "direct" => "Новый личный чат",
            "group" => "Новый групповой чат",
            _ => "Новый канал",
        }, form, maxWidth: guildId is null ? 600 : 420, activity: guildId is null);
    }

    private async Task CreateAndOpenChat(MessengerClient source, CreateChat request)
    {
        if (client != source)
            return;
        var form = dialog;
        var result = await source.Post<JsonElement>("api/chats", request);
        var id = result.GetProperty("id").GetGuid();
        await AfterWorkspaceCreation(source, form, request.Type switch
        {
            "room" => "Голосовая комната создана",
            "channel" => "Канал создан",
            _ => "Чат создан",
        }, async () =>
        {
            var updated = await source.Get<ChatInfo[]>("api/chats");
            if (client != source)
                return;
            chats = updated;
            if (request.Type is "direct" or "group")
            {
                selectedGuild = null;
                navigationSection = "Чаты";
            }
            if (chats.FirstOrDefault(chat => chat.Id == id) is { Type: not "room" } created)
                await SelectChat(created);
            else
                RebuildNavigation();
        });
    }

    private async Task AfterWorkspaceCreation(MessengerClient source, Border? form, string title, Func<Task> open)
    {
        if (client != source)
            return;
        workspaceRevision++;
        if (dialog == form && form is not null)
            CloseDialog();
        try
        {
            await open();
        }
        catch (Exception exception)
        {
            ClientDiagnostics.Record(title, exception);
            if (client == source && dialog is null)
                await ShowDialog(title, Text("Не удалось обновить экран. Откройте список ещё раз."));
        }
    }

    private static TextBox UserLookupInput()
    {
        var input = Input("логин");
        var prefix = Text("@", 14, "muted");
        prefix.Margin = new Thickness(10, 0, 0, 0);
        prefix.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        input.InnerLeftContent = prefix;
        input.TextChanged += (_, _) => prefix.IsVisible = input.Text?.TrimStart().StartsWith('@') != true;
        Avalonia.Automation.AutomationProperties.SetName(input, "Логин пользователя");
        return input;
    }

    private static Task<Profile[]> FindUsers(MessengerClient source, string? query)
    {
        var login = (query ?? "").Trim().TrimStart('@').Trim();
        return login.Length == 0
            ? Task.FromResult(Array.Empty<Profile>())
            : source.Get<Profile[]>($"api/users?search={Uri.EscapeDataString(login)}");
    }

    private async Task ShowContacts()
    {
        var search = UserLookupInput();
        var results = new StackPanel { Spacing = 8 };
        var friends = await client!.Get<FriendInfo[]>("api/friends");
        foreach (var friend in friends)
        {
            var person = Column(
                Text(friend.UserName),
                Text(
                    friend.Status == "accepted" ? "В друзьях"
                        : friend.Incoming ? "Входящая заявка"
                        : "Заявка отправлена",
                    11
                )
            );
            if (friend.Incoming && friend.Status == "pending")
                person.Children.Add(
                    Button(
                        "Принять",
                        () =>
                            Run(async () =>
                            {
                                await client.Mutate(
                                    $"api/friends/{friend.UserId}",
                                    HttpMethod.Post
                                );
                                await ShowContacts();
                            })
                    )
                );
            person.Children.Add(
                Button(
                    "Удалить контакт",
                    () =>
                        Run(async () =>
                        {
                            await client.Mutate($"api/friends/{friend.UserId}", HttpMethod.Delete);
                            await ShowContacts();
                        })
                )
            );
            results.Children.Add(Card(person));
        }
        var find = Button(
            "Найти",
            () =>
                Run(async () =>
                {
                    results.Children.Clear();
                    var people = await FindUsers(client, search.Text);
                    if (people.Length == 0)
                        results.Children.Add(Text(string.IsNullOrWhiteSpace(search.Text)
                            ? "Введите @логин пользователя."
                            : "Пользователь с таким логином не найден."));
                    foreach (var person in people.Where(person => person.Id != profile?.Id))
                    {
                        results.Children.Add(
                            Card(
                                Column(
                                    PersonIdentity(
                                        person.DisplayName == "" ? person.UserName : person.DisplayName,
                                        person.Id, person.AvatarVersion, "@" + person.UserName),
                                    Button(
                                        "Написать",
                                        () =>
                                            Run(async () =>
                                            {
                                                if (client is { } source)
                                                    await WriteToMember(source, person.Id);
                                            })
                                    ),
                                    Button(
                                        "Добавить в друзья",
                                        () =>
                                            Run(() =>
                                                client.Mutate(
                                                    $"api/friends/{person.Id}",
                                                    HttpMethod.Post
                                                )
                                            )
                                    )
                                )
                            )
                        );
                    }
                })
        );
        await ShowDialog("Люди и друзья", Column(search, find, results), activity: true);
    }

    private Task StartCall() => selectedChat is { } chat ? StartCallForChat(chat) : Task.CompletedTask;

    private async Task StartCallForChat(ChatInfo chat)
    {
        if (client is not { } source || joiningCall)
            return;
        joiningCall = true;
        try { await StartCallForChat(source, chat); }
        finally { joiningCall = false; }
    }

    private bool joiningCall;

    private async Task StartCallForChat(MessengerClient source, ChatInfo chat)
    {
        var calls = await source.Get<CallInfo[]>("api/calls");
        if (client != source || (chat.Type == "room" ? selectedGuild != chat.GuildId : selectedChat?.Id != chat.Id))
            return;
        if (calls.FirstOrDefault(call => call.ChatId == chat.Id && call.Status == "live") is { } active)
        {
            await OpenCall(active.Id);
            return;
        }
        if (chat is { Type: "room", Managed: true } && CanManageChat(chat))
        {
            foreach (var extension in clientPlugins.Values.ToArray())
                if (await extension.OpenCallAudience(PluginContext(chat)))
                    return;
        }
        if (chat.Type is "direct" or "room")
        {
            var call = await source.Post<CallInfo>(
                "api/calls",
                new CallRequest { ChatId = chat.Id, RingAll = chat.Type == "direct" }
            );
            if (client == source)
                await OpenCall(call.Id);
            return;
        }

        var members = await source.Get<MemberInfo[]>($"api/chats/{chat.Id}/members");
        if (client != source || selectedChat?.Id != chat.Id)
            return;

        var everyone = new CheckBox { Content = "Все", IsChecked = true };
        var choices = members
            .Where(member => member.UserId != profile?.Id && member.CanConnect)
            .OrderBy(MemberName)
            .Select(member =>
            {
                var check = new CheckBox
                {
                    Content = PersonIdentity(MemberName(member), member.UserId, member.AvatarVersion),
                    IsChecked = true,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                };
                Avalonia.Automation.AutomationProperties.SetName(check, MemberName(member));
                return (member.UserId, Check: check);
            })
            .ToArray();
        var synchronizing = false;
        everyone.IsEnabled = choices.Length > 0;
        everyone.IsChecked = choices.Length > 0;
        everyone.IsCheckedChanged += (_, _) =>
        {
            if (synchronizing)
                return;
            synchronizing = true;
            foreach (var (_, choice) in choices)
                choice.IsChecked = everyone.IsChecked == true;
            synchronizing = false;
        };
        var form = Column(everyone);
        foreach (var (_, choice) in choices)
        {
            choice.IsCheckedChanged += (_, _) =>
            {
                if (synchronizing)
                    return;
                synchronizing = true;
                var count = choices.Count(item => item.Check.IsChecked == true);
                everyone.IsChecked = count == 0 ? false : count == choices.Length ? true : null;
                synchronizing = false;
            };
            form.Children.Add(choice);
        }
        form.Children.Add(
            Primary("Начать звонок", () => Run(async () =>
            {
                if (client != source || selectedChat?.Id != chat.Id)
                    return;
                var call = await source.Post<CallInfo>(
                    "api/calls",
                    new CallRequest
                    {
                        ChatId = chat.Id,
                        RingAll = false,
                        RingUserIds = choices
                            .Where(item => item.Check.IsChecked == true)
                            .Select(item => item.UserId)
                            .ToArray(),
                    }
                );
                CloseDialog();
                await OpenCall(call.Id);
            }))
        );
        await ShowDialog("Кому позвонить", form);
    }

    private async Task OpenCall(Guid callId)
    {
        if (callPlatform is not null)
        {
            await ShowCall(callId);
            return;
        }
        if (await TryOpenHostedDirectCall(callId)) return;
        var bridge = await client!.Post<JsonElement>($"api/auth/bridge?callId={callId}");
        var address = new Uri(
            client.Server,
            $"avalonia/index.html#launch={bridge.GetProperty("code").GetString()}"
        );
        if (openCallWindow is not null)
            await openCallWindow(callId, address);
        else if (TopLevel.GetTopLevel(this) is { } top)
            await top.Launcher.LaunchUriAsync(address);
    }

    private MessengerTheme currentTheme = new();

    private async Task ImportTheme()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(
            new() { Title = "Импорт темы", AllowMultiple = false }
        );
        if (files.Count == 0)
            return;
        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        await ApplyImportedTheme(await reader.ReadToEndAsync());
    }

    private void ApplyTheme()
    {
        Background = Brush.Parse(currentTheme.Colors["background"]);
        MessengerStyles.ApplyPalette(this, currentTheme, IsDarkAppearance);
        activeCall?.ApplyTheme(currentTheme);
    }

    private async Task ExportTheme(bool qr)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var file = await top.StorageProvider.SaveFilePickerAsync(
            new() { SuggestedFileName = qr ? "qsock-theme.png" : "qsock-theme.json" }
        );
        if (file is null)
            return;
        var bytes = qr
            ? currentTheme.QrPng()
            : System.Text.Encoding.UTF8.GetBytes(currentTheme.Export());
        await WriteThemeFile(file, bytes);
    }

    private async Task SaveThemeFile(string name, byte[] bytes)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var file = await top.StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = name });
        if (file is not null)
            await WriteThemeFile(file, bytes);
    }

    private static async Task WriteThemeFile(IStorageFile file, byte[] bytes)
    {
        await using var stream = await file.OpenWriteAsync();
        await stream.WriteAsync(bytes);
    }
}
