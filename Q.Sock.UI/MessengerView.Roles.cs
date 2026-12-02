using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private async Task ShowSpaceRoles(MessengerClient source, Guid guildId)
    {
        var path = $"api/guilds/{guildId}/roles";
        var roles = await source.Get<SpaceRoleInfo[]>(path);
        var list = Column();
        foreach (var role in roles)
        {
            var name = RoleLabelText(role.Name, role.Color);
            list.Children.Add(Card(Column(name, Text($"Приоритет {role.Position}", 12, "secondary"),
                Button("Изменить", () => Run(() => EditSpaceRole(source, guildId, role))))));
        }
        list.Children.Add(Primary("Создать роль", () => Run(() => EditSpaceRole(source, guildId, new() { Position = 1 }))));
        await ShowDialog("Роли пространства", list, 450);
    }

    private Task EditSpaceRole(MessengerClient source, Guid guildId, SpaceRoleInfo role)
    {
        var path = $"api/guilds/{guildId}/roles";
        var name = Input("Название роли", role.Name);
        var position = new NumericUpDown { Minimum = 1, Maximum = 1000, Value = role.Position, Increment = 1 };
        var section = new CheckBox { Content = "Показывать отдельным разделом", IsChecked = role.SeparateSection };
        var useColor = new CheckBox { Content = "Цвет ника", IsChecked = role.Color is not null };
        var picker = new ColorPicker
        {
            Color = role.Color is not null && Color.TryParse(role.Color, out var initial)
                ? initial : Color.Parse("#4c91ce"),
            IsAlphaEnabled = false,
            IsVisible = role.Color is not null,
        };
        useColor.IsCheckedChanged += (_, _) => picker.IsVisible = useColor.IsChecked == true;
        var form = Column(name, Text("Приоритет (чем выше число, тем выше роль)", 13, "secondary"),
            position, section, useColor, picker,
            Primary("Сохранить", () => Run(async () =>
            {
                var color = picker.Color;
                await source.Post<SpaceRoleInfo>(path, new SpaceRoleInfo
                {
                    Id = role.Id, Name = name.Text ?? "", Position = (int)(position.Value ?? 1),
                    Color = useColor.IsChecked == true ? $"#{color.R:X2}{color.G:X2}{color.B:X2}" : null,
                    SeparateSection = section.IsChecked == true,
                });
                await LoadConversationMembers();
                await ShowSpaceRoles(source, guildId);
            })));
        form.Styles.Add(new StyleInclude(new Uri("avares://Q.Sock.UI/"))
        {
            Source = new Uri("avares://Avalonia.Controls.ColorPicker/Themes/Fluent/Fluent.xaml"),
        });
        if (role.Id != Guid.Empty)
        {
            var delete = Button("Удалить роль", () => Run(async () =>
            {
                await source.Mutate($"{path}/{role.Id}", HttpMethod.Delete);
                await LoadConversationMembers();
                await ShowSpaceRoles(source, guildId);
            }));
            delete.Classes.Add("danger");
            form.Children.Add(delete);
        }
        return ShowDialog("Роль пространства", form, 440);
    }

    private async Task ShowRoleAssignments(MessengerClient source, Guid guildId, MemberInfo member, Func<Task> refreshMembers)
    {
        var path = $"api/guilds/{guildId}/roles";
        var roles = await source.Get<SpaceRoleInfo[]>(path);
        var assigned = member.Roles.Select(role => role.Id).ToHashSet();
        var list = Column(PersonIdentity(MemberName(member), member.UserId, member.AvatarVersion));
        foreach (var role in roles)
        {
            var check = new CheckBox { Content = role.Name, IsChecked = assigned.Contains(role.Id) };
            check.IsCheckedChanged += async (_, _) => await Run(async () =>
            {
                check.IsEnabled = false;
                try
                {
                    await source.Mutate($"{path}/{role.Id}/members/{member.UserId}", HttpMethod.Put,
                        new { assigned = check.IsChecked == true });
                    await refreshMembers();
                }
                finally
                {
                    check.IsEnabled = true;
                }
            });
            list.Children.Add(check);
        }
        if (roles.Length == 0)
            list.Children.Add(Button("Настроить роли", () => Run(() => ShowSpaceRoles(source, guildId))));
        await ShowDialog("Роли участника", list, 390);
    }
}
