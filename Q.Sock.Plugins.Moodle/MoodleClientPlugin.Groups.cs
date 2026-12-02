using Avalonia.Controls;
using Q.Sock.Shared.Models;
using Q.Sock.UI;
using Q.Sock.UI.Plugins;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.Plugins.Moodle;

public sealed partial class MoodleClientPlugin
{
    private static readonly string[] GroupColors =
        ["#77b6ed", "#d49aeb", "#6ac9ac", "#e2a577", "#e78eac", "#a4afea", "#acd57c", "#e58985"];

    private static string SpaceRoute(Guid guildId) => $"api/modules/moodle/spaces/{guildId}";

    private static Task<CourseGroup[]> Groups(ClientPluginContext context, Guid guildId) =>
        context.Client.Get<CourseGroup[]>($"{SpaceRoute(guildId)}/groups");

    public override async Task EnrichMembers(ClientPluginContext context, IReadOnlyList<MemberInfo> members)
    {
        if (context.Guild is not { Managed: true } guild || !context.ServerModuleIds.Contains(Id))
            return;

        var groups = (await Groups(context, guild.Id))
            .OrderBy(group => group.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(group => group.Key, StringComparer.Ordinal).ToArray();
        var byUser = groups.SelectMany((group, index) => group.Members.Select(member => (group, index, member)))
            .ToLookup(item => item.member.UserId);
        foreach (var member in members)
        {
            var roles = member.Roles.ToList();
            foreach (var (group, index, assignment) in byUser[member.UserId])
            {
                roles.Add(new()
                {
                    Name = group.Name,
                    Section = group.Name,
                    Color = GroupColors[index % GroupColors.Length],
                    Position = int.MaxValue - index,
                });
                if (assignment.Subgroup is int subgroup)
                    roles.Add(new() { Name = $"{group.Name} · {SubgroupName(subgroup)}", Position = 3 - subgroup });
            }
            member.Roles = roles.ToArray();
        }
    }

    private static ClientUiAction SubgroupAction(ClientPluginContext context, Guid guildId, ClientUiLocation location) =>
        new()
        {
            Id = "moodle.subgroups",
            Title = "Подгруппы",
            Icon = "GroupsOutlined",
            Location = location,
            Execute = () => ShowSubgroups(context, guildId),
        };

    private static async Task ShowSubgroups(ClientPluginContext context, Guid guildId)
    {
        var groups = await Groups(context, guildId);
        var members = (await context.Client.Get<MemberInfo[]>($"api/guilds/{guildId}/members"))
            .Where(member => member.Role == "student").ToDictionary(member => member.UserId);
        var form = Column();
        if (groups.Length == 0)
            form.Children.Add(Text("Добавьте группы в курс Moodle и синхронизируйте его.", 14, "secondary"));

        foreach (var group in groups.OrderBy(group => group.Name))
        {
            var choices = group.Members.Where(member => members.ContainsKey(member.UserId))
                .OrderBy(member => members[member.UserId].DisplayName)
                .Select(member => (member, check: new CheckBox())).ToArray();
            if (choices.Length == 0)
                continue;
            var rows = Column();
            foreach (var (member, check) in choices)
            {
                check.Content = StudentLabel(members[member.UserId], member.Subgroup);
                rows.Children.Add(check);
            }
            var selector = new ComboBox
            {
                ItemsSource = new[] { "Без подгруппы", SubgroupName(1), SubgroupName(2) },
                SelectedIndex = 1,
            };
            var feedback = Text("", 13, "secondary");
            var save = Primary("Назначить выбранным", async () =>
            {
                var selected = choices.Where(item => item.check.IsChecked == true).ToArray();
                if (selected.Length == 0)
                {
                    feedback.Text = "Отметьте студентов.";
                    return;
                }
                int? subgroup = selector.SelectedIndex == 0 ? null : selector.SelectedIndex;
                await context.Client.Mutate($"{SpaceRoute(guildId)}/subgroup", HttpMethod.Put,
                    new { groupKey = group.Key, subgroup, userIds = selected.Select(item => item.member.UserId).ToArray() });
                foreach (var (member, check) in selected)
                {
                    check.Content = StudentLabel(members[member.UserId], subgroup);
                    check.IsChecked = false;
                }
                feedback.Text = $"Обновлено: {selected.Length}";
                await context.RefreshMembers();
            });
            rows.Children.Add(selector);
            rows.Children.Add(save);
            rows.Children.Add(feedback);
            form.Children.Add(new Expander { Header = group.Name, Content = rows, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch });
        }
        await context.OpenDialog("Подгруппы курса", form, 520);
    }

    public override async Task<bool> OpenCallAudience(ClientPluginContext context)
    {
        if (context.Chat is not { Managed: true, Type: "room", GuildId: Guid guildId } room ||
            !context.ServerModuleIds.Contains(Id))
            return false;
        var course = (await context.Client.Get<MoodleCourse[]>("api/modules/moodle/courses"))
            .FirstOrDefault(course => course.RoomId == room.Id);
        if (course is null)
            return false;
        var groups = await Groups(context, guildId);
        if (groups.Length == 0)
            return false;
        var names = (await context.Client.Get<MemberInfo[]>($"api/chats/{room.Id}/members"))
            .ToDictionary(member => member.UserId, member => member.DisplayName);
        var form = Column();
        var recipients = new Expander { Header = "Участники" };
        var selection = new List<(CourseGroup Group, int? Subgroup, CheckBox Check)>();
        var excluded = new HashSet<Guid>();
        var feedback = Text("", 13, "secondary");
        var start = Primary("Начать без приглашений", async () =>
        {
            var selected = selection.Where(item => item.Check.IsChecked == true)
                .Select(item => new { item.Group.Key, item.Subgroup }).ToArray();
            var call = selected.Length == 0
                ? await context.Client.Post<CallInfo>("api/calls", new CallRequest { ChatId = room.Id, RingAll = false })
                : await context.Client.Post<CallInfo>($"{SpaceRoute(guildId)}/calls",
                    new { groups = selected, excludedUserIds = excluded.ToArray() });
            await context.OpenCall(call.Id);
        });

        void Refresh()
        {
            var selected = selection.Where(item => item.Check.IsChecked == true).ToArray();
            var people = selected.SelectMany(item => item.Group.Members.Where(member =>
                    member.CanConnect && member.UserId != context.Profile?.Id &&
                    (item.Subgroup is null || item.Subgroup == member.Subgroup)))
                .Select(member => member.UserId).Distinct().OrderBy(id => names.GetValueOrDefault(id)).ToArray();
            var rows = Column();
            void UpdateCount()
            {
                var count = people.Count(id => !excluded.Contains(id));
                start.Content = selected.Length == 0 ? "Начать без приглашений" : $"Позвонить · {count}";
                start.IsEnabled = selected.Length == 0 || count > 0;
            }
            foreach (var id in people)
            {
                var check = new CheckBox { Content = names.GetValueOrDefault(id, "Участник"), IsChecked = !excluded.Contains(id) };
                check.IsCheckedChanged += (_, _) =>
                {
                    if (check.IsChecked == true)
                        excluded.Remove(id);
                    else
                        excluded.Add(id);
                    UpdateCount();
                };
                rows.Children.Add(check);
            }
            recipients.IsVisible = people.Length > 0;
            recipients.Content = rows;
            feedback.Text = selected.Length > 0 && people.Length == 0 ? "В выбранных группах нет доступных участников." : "";
            UpdateCount();
        }

        foreach (var group in groups.OrderBy(group => group.Name))
        {
            var options = Column();
            foreach (int? subgroup in new int?[] { null, 1, 2 })
            {
                var check = new CheckBox { Content = subgroup is int number ? SubgroupName(number) : "Вся группа" };
                check.IsCheckedChanged += (_, _) => Refresh();
                options.Children.Add(check);
                selection.Add((group, subgroup, check));
            }
            form.Children.Add(new Expander { Header = group.Name, Content = options, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch });
        }
        form.Children.Add(recipients);
        form.Children.Add(feedback);
        form.Children.Add(start);
        Refresh();
        await context.OpenDialog("Кому позвонить", form, 480);
        return true;
    }

    private static string StudentLabel(MemberInfo student, int? subgroup) =>
        $"{student.DisplayName} · {(subgroup is int number ? SubgroupName(number) : "Без подгруппы")}";

    private static string SubgroupName(int number) => $"{number}-я подгруппа";

    public sealed record CourseGroup(string Key, string Name, GroupMember[] Members);
    public sealed record GroupMember(Guid UserId, int? Subgroup, bool CanConnect);
}
