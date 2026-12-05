using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Q.Sock.Core;
using static Q.Sock.UI.UiFactory;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private async Task ShowSettings()
    {
        var model = new SettingsViewModel
        {
            AccountHeading = browserOrigin is null ? "Аккаунты и серверы" : "Аккаунты",
            AddAccountLabel = browserOrigin is null
                ? "Добавить аккаунт или сервер"
                : "Добавить аккаунт",
            SessionOnly = accountRepository is IAccountPersistenceStatus { SessionOnly: true },
            ShowRotation = displaySettings is not null,
            ShowPlugins = browserOrigin is null,
            AllowRotation = displaySettings?.AllowRotation == true,
            IsAdmin = profile?.IsAdmin == true,
            PluginsCommand = new(() => Run(ShowClientPlugins)),
            AddAccountCommand = new(() =>
            {
                CloseDialog();
                ShowLogin();
                return Task.CompletedTask;
            }),
            AdminCommand = new(() => Run(ShowAdmin)),
        };
        model.RotationChanged += async (_, _) =>
        {
            if (displaySettings is not null)
                await Run(() => displaySettings.SetAllowRotation(model.AllowRotation));
        };
        foreach (var saved in VisibleAccounts())
        {
            model.Accounts.Add(
                new(
                    browserOrigin is null ? saved.ToString() : saved.Portrait?.Name ?? saved.UserName,
                    new(() =>
                        Run(async () =>
                        {
                            await ConnectAccount(saved);
                            CloseDialog();
                        })
                    ),
                    new(() =>
                        Run(async () =>
                        {
                            accounts.Remove(saved);
                            (notifications as IAndroidPushNotifications)?.Forget(saved.SessionId);
                            await accountRepository.SaveAsync(accounts);
                            await ShowSettings();
                        })
                    ),
                    ReferenceEquals(saved, account)
                )
            );
        }
        await ShowDialog("Настройки", new SettingsView { DataContext = model }, activity: true);
    }

    private async Task ShowDeviceSessions()
    {
        if (client is not { } source)
            return;
        var devices = await source.Get<DeviceSessionResponse[]>("api/sessions");
        if (client != source)
            return;

        var current = new StackPanel { Spacing = 4 };
        var others = new StackPanel { Spacing = 4 };
        var address = source.Server.Authority;
        var empty = Text("Других активных сеансов нет", 13, "muted");
        foreach (var device in devices.OrderByDescending(device => device.LastActivityAtUtc))
        {
            var stack = device.IsCurrent ? current : others;
            var rawName = device.DeviceName?.Trim();
            var name = string.IsNullOrEmpty(rawName)
                ? device.IsCurrent ? deviceName : "Устройство"
                : rawName.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "Браузер" : rawName;
            var icon = name.StartsWith("Android", StringComparison.OrdinalIgnoreCase) ? "PhoneAndroid"
                : name.StartsWith("Браузер", StringComparison.OrdinalIgnoreCase) ? "Language"
                : name.StartsWith("Windows", StringComparison.OrdinalIgnoreCase) ? "Computer" : "Devices";
            var date = DateTime.SpecifyKind(device.LastActivityAtUtc, DateTimeKind.Utc).ToLocalTime();
            Border? row = null;
            row = DeviceSessionRow(name, address, $"{date:dd.MM.yyyy HH:mm}", icon, () => Run(async () =>
            {
                if (client != source)
                    return;
                await RevokeSession(source, device);
                stack.Children.Remove(row!);
                empty.IsVisible = others.Children.Count == 0;
            }));
            stack.Children.Add(row);
        }
        empty.IsVisible = others.Children.Count == 0;
        var revokeOthers = Danger("Завершить все другие сеансы", () => ShowDialog(
            "Завершить другие сеансы?",
            Column(Text("Это устройство останется в аккаунте."),
                Button("Отмена", ShowDeviceSessions),
                Danger("Завершить другие сеансы", () => Run(async () =>
                {
                    if (client != source) return;
                    await source.Mutate("api/sessions/others", HttpMethod.Delete);
                    await ShowDeviceSessions();
                })))));
        revokeOthers.IsVisible = others.Children.Count > 0;
        var body = Column(Text("Это устройство", 14, "accentText", true), current, revokeOthers,
            Text("Другие сеансы", 14, "accentText", true), others, empty);
        others.Children.CollectionChanged += (_, _) => revokeOthers.IsVisible = others.Children.Count > 0;
        await ShowDialog("Активные устройства", body, activity: true);
    }

    internal static Border DeviceSessionRow(string name, string address, string activity, string icon, Func<Task> revoke)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*,Auto"), ColumnSpacing = 10 };
        var platform = new MaterialIcon(icon, 22) { VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(platform);
        var identity = Column(Ellipsis(name, 14, strong: true), Text($"{address} · {activity}", 12, "muted"));
        identity.Spacing = 3;
        Grid.SetColumn(identity, 1);
        row.Children.Add(identity);
        var confirmation = Column(Text("Завершить этот сеанс?", 13));
        confirmation.IsVisible = false;
        var dismiss = Button("Отмена", () =>
        {
            confirmation.IsVisible = false;
            return Task.CompletedTask;
        });
        var confirm = Danger("Завершить", revoke);
        confirmation.Children.Add(Row(dismiss, confirm));
        var end = IconButton("Close", "Завершить сессию", () =>
        {
            confirmation.IsVisible = !confirmation.IsVisible;
            return Task.CompletedTask;
        }, compact: true);
        Grid.SetColumn(end, 2);
        row.Children.Add(end);
        return Surface(Column(row, confirmation), "panel", new Thickness(10, 4), 8);
    }

    private async Task RevokeSession(MessengerClient source, DeviceSessionResponse session)
    {
        await source.Mutate($"api/sessions/{session.Id}", HttpMethod.Delete);
        if (session.IsCurrent && client == source)
        {
            accounts.Remove(account!);
            (notifications as IAndroidPushNotifications)?.Forget(session.Id);
            await accountRepository.SaveAsync(accounts);
            ShowLogin();
        }
    }
}
