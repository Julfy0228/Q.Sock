using System.Text.Json;
using Avalonia.Controls;
using Q.Sock.Shared.Models;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private string RoleLabel(string role) => ExtensionRoleCaption(role);

    private async Task PickUser(Func<Profile, Task> select, IReadOnlySet<Guid>? excluded = null)
    {
        var source = client!;
        var query = UserLookupInput();
        var results = new StackPanel { Spacing = 10 };
        var contacts = new StackPanel { Spacing = 6 };
        var known = await source.Get<Profile[]>("api/users/contacts");
        if (source != client)
            return;
        foreach (var person in known.Where(CanPick))
            contacts.Children.Add(UserButton(person));
        await ShowDialog(
            "Выбор пользователя",
            Column(
                query,
                Button(
                    "Найти",
                    () =>
                        Run(async () =>
                        {
                            var people = await FindUsers(source, query.Text);
                            results.Children.Clear();
                            foreach (var person in people.Where(CanPick))
                                results.Children.Add(UserButton(person));
                            if (results.Children.Count == 0)
                                results.Children.Add(Text(string.IsNullOrWhiteSpace(query.Text)
                                    ? "Введите @логин пользователя."
                                    : "Пользователь с таким логином не найден."));
                        })
                ),
                results,
                new StackPanel { IsVisible = contacts.Children.Count > 0, Spacing = 6,
                    Children = { Text("Контакты из личных чатов", 13, "secondary"), contacts } }
            )
        );

        bool CanPick(Profile person) => person.Id != profile?.Id && excluded?.Contains(person.Id) != true;

        Button UserButton(Profile person)
        {
            var name = string.IsNullOrWhiteSpace(person.DisplayName) ? person.UserName : person.DisplayName;
            var button = Button(name, () => Run(() => select(person)));
            button.Content = PersonIdentity(name, person.Id, person.AvatarVersion, "@" + person.UserName);
            button.Classes.Add("nav");
            button.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
            return button;
        }
    }

    private async Task ShowSpace()
    {
        var guild = guilds.FirstOrDefault(item => item.Id == selectedGuild);
        if (guild is null || client is not { } source)
            return;
        var members = await source.Get<MemberInfo[]>($"api/guilds/{guild.Id}/members");
        await EnrichSpaceMembers(members);
        if (client != source || selectedGuild != guild.Id)
            return;
        var list = Column();
        if (guild.Managed)
            list.Children.Add(Text("Название, состав и роли управляются интеграцией сервера."));
        if (guild.CanManage)
        {
            list.Children.Add(IconButton("PhotoLibraryOutlined", "Установить аватар пространства",
                () => Run(() => SetAvatar(guild.Id))));
            if (guild.AvatarVersion is not null)
                list.Children.Add(Danger("Удалить аватар", () => Run(async () =>
                {
                    await source.Mutate($"api/avatars/space/{guild.Id}", HttpMethod.Delete);
                    await RefreshWorkspace();
                    await ShowSpace();
                })));
        }
        if (guild.CanManage)
            list.Children.Add(IconButton("AdminPanelSettingsOutlined", "Роли пространства",
                () => Run(() => ShowSpaceRoles(source, guild.Id))));
        if (guild.CanManage && !guild.Managed)
        {
            list.Children.Add(
                Button(
                    "Переименовать",
                    () =>
                        ShowTextForm(
                            "Название пространства",
                            "Название",
                            guild.Name,
                            async value =>
                            {
                                await client.Mutate(
                                    $"api/guilds/{guild.Id}",
                                    HttpMethod.Patch,
                                    new NamedRequest { Name = value }
                                );
                                await RefreshWorkspace();
                            }
                        )
                )
            );
            list.Children.Add(
                Button(
                    "Добавить участника",
                    () =>
                        Run(() =>
                            PickUser(async person =>
                            {
                                await client.Mutate(
                                    $"api/guilds/{guild.Id}/members/{person.Id}",
                                    HttpMethod.Put,
                                    new MemberUpdate()
                                );
                                await ShowSpace();
                            }, members.Select(member => member.UserId).ToHashSet())
                        )
                )
            );
        }
        var owner = members.Any(member => member.UserId == profile?.Id && member.Role == "owner");
        foreach (var section in MemberSections(members))
        {
            if (section.Key is not null)
                list.Children.Add(Text(section.Key, 13, "secondary", strong: true));
            foreach (var member in section)
                list.Children.Add(SpaceMemberRow(member));
        }

        Control SpaceMemberRow(MemberInfo member)
        {
            var id = member.UserId;
            var role = member.Role;
            var name = MemberName(member);
            var actions = new ContextMenu();
            if (id != profile?.Id)
                AddMemberAction(actions, "Написать", () => WriteToMember(source, id));
            AddSpaceProfile(actions, member);
            if (guild.CanManage)
                AddMemberAction(actions, "Роли пространства",
                    () => ShowRoleAssignments(source, guild.Id, member, LoadConversationMembers),
                    icon: "AdminPanelSettingsOutlined");
            var canManage = !guild.Managed && (owner || profile?.IsAdmin == true)
                && role != "owner" && id != profile?.Id;
            Func<string, Task>? changeRole = null;
            if (canManage)
            {
                AddMemberAction(actions, "Исключить из пространства", async () =>
                {
                    await source.Mutate($"api/guilds/{guild.Id}/members/{id}", HttpMethod.Delete);
                    if (client == source && selectedGuild == guild.Id)
                        await ShowSpace();
                }, destructive: true);
                if (role is "member" or "moderator")
                    changeRole = async value =>
                    {
                        await source.Mutate(
                            $"api/guilds/{guild.Id}/members/{id}",
                            HttpMethod.Put,
                            new MemberUpdate { Role = value }
                        );
                        if (client == source && selectedGuild == guild.Id)
                            await ShowSpace();
                    };
            }
            var primary = PrimarySpaceRole(member);
            return MemberRow(name, id, role, primary?.Section is null ? member.Groups : [],
                actions, changeRole, member.AvatarVersion, primary?.Color);
        }
        if (!guild.Managed && (owner || profile?.IsAdmin == true))
            list.Children.Add(
                Danger(
                    "Удалить пространство…",
                    () =>
                        ShowDialog(
                            "Удаление пространства",
                            Column(
                                Text(
                                    $"Удалить пространство «{guild.Name}» вместе с его каналами и перепиской?"
                                ),
                                Danger(
                                    "Удалить",
                                    () =>
                                        Run(async () =>
                                        {
                                            var result = await client.Delete<JsonElement>(
                                                $"api/guilds/{guild.Id}"
                                            );
                                            status.Text = result.GetProperty("pending").GetBoolean()
                                                ? "Заявка передана администратору"
                                                : "Пространство удалено";
                                            selectedGuild = null;
                                            CloseDialog();
                                            await RefreshWorkspace();
                                        })
                                )
                            )
                        )
                )
            );
        await ShowDialog(guild.Name, list);
    }
}
