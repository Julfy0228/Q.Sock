using Q.Sock.Core;
using Q.Sock.Shared.Models;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;
using Avalonia.Controls;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private LoginView? loginView;
    private Func<Task>? refreshLoginIdentity;
    private readonly HashSet<SavedAccount> expiredSavedAccounts = [];

    private async Task ConnectSavedAccount(SavedAccount saved)
    {
        if (!expiredSavedAccounts.Contains(saved))
        {
            try
            {
                await ConnectAccount(saved);
                return;
            }
            catch (HttpRequestException error) when (error.StatusCode is
                System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
            {
                expiredSavedAccounts.Add(saved);
            }
        }
        status.Text = "";
        ShowLogin(saved);
        loginView?.FocusPassword();
    }

    private void ShowLogin(SavedAccount? prefill = null)
    {
        showingLogin = true;
        (notifications as IBrowserPushNotifications)?.SetActiveAccount(null);
        (notifications as IAndroidPushNotifications)?.SetActiveSession(null);
        CloseDialog();
        root.Children.Clear();
        var model = new LoginViewModel(
            login: input =>
                Run(() => Authenticate(input.ServerUrl, input.UserName, input.Password, false)),
            register: input =>
                Run(() => Authenticate(input.ServerUrl, input.UserName, input.Password, true)),
            refreshServer: RefreshLoginServer,
            help: ShowDocumentation
        )
        {
            ServerUrl = browserOrigin ?? prefill?.ServerUrl ?? account?.ServerUrl ?? "http://127.0.0.1:5210",
            UserName = prefill?.UserName ?? "",
            ShowServer = browserOrigin is null,
            Hint = browserOrigin is null ? "Введите логин и пароль выбранного сервера." : "",
            AllowRegistration = serverInfo?.Policy.AllowRegistration == true,
            Notice = status.Text is { Length: > 0 } message && message != "Q.Sock" ? message : "",
            SettingsCommand = new(() => Run(ShowLoginSettings)),
        };
        foreach (var saved in accounts)
            model.SavedAccounts.Add(
                new(saved.Portrait?.Name ?? saved.UserName, new(() => Run(() => ConnectSavedAccount(saved))),
                    SavedAvatar(saved), browserOrigin is null ? new Uri(saved.ServerUrl).Authority : "",
                    expiredSavedAccounts.Contains(saved))
            );
        loginView = new LoginView { DataContext = model };
        loginView.SetViewport(ContentViewport);
        root.Children.Add(loginView);
        refreshLoginIdentity = () => model.RefreshServerCommand.ExecuteAsync();
    }

    private Task ShowLoginSettings()
    {
        var settings = Column(
            IconButton("PaletteOutlined", "Настроить цвета", () => Run(ShowThemeEditor)),
            Button("Импорт темы из JSON", () => Run(ImportTheme)),
            Button("Импорт QR-кода из изображения", () => Run(ImportQrTheme)),
            Button("Показать QR-код темы", () => Run(ShowThemeQr))
        );
        if (displaySettings is { } display)
        {
            var rotate = new ToggleSwitch { Content = "Разрешить поворот экрана", IsChecked = display.AllowRotation };
            rotate.IsCheckedChanged += async (_, _) => await Run(() => display.SetAllowRotation(rotate.IsChecked == true));
            settings.Children.Add(rotate);
        }
        return ShowDialog("Настройки приложения", settings, activity: true);
    }

    private async Task RefreshLoginServer(LoginViewModel model)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using var transport = new MessengerClient(model.ServerUrl);
            var info = await transport.PublicGet<ServerInfo>("api/server", timeout.Token);
            if (!showingLogin || loginView?.DataContext != model)
                return;
            serverInfo = info;
            model.Hint = "Введите логин и пароль выбранного сервера.";
            model.AllowRegistration = info.Policy.AllowRegistration;
        }
        catch (Exception exception)
            when (exception
                    is HttpRequestException
                        or System.Net.WebException
                        or OperationCanceledException
                        or ArgumentException
            )
        {
            if (!showingLogin || loginView?.DataContext != model)
                return;
            model.Hint = "Сервер недоступен. Проверьте адрес подключения.";
            model.AllowRegistration = false;
        }
    }
}
