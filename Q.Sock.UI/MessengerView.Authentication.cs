using Q.Sock.Core;
using Avalonia.Automation;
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
    private long loginServerRequest;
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

    private IEnumerable<SavedAccount> VisibleAccounts() =>
        accounts.Where(saved => browserOrigin is null ||
            (Uri.TryCreate(saved.ServerUrl, UriKind.Absolute, out var savedServer) &&
             Uri.TryCreate(browserOrigin, UriKind.Absolute, out var origin) &&
             savedServer.GetLeftPart(UriPartial.Authority).Equals(
                 origin.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase)));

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
            register: ShowRegistration,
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
        foreach (var saved in VisibleAccounts())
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

    private Task ShowRegistration(LoginViewModel model)
    {
        var username = Input("Имя пользователя", model.UserName);
        var password = Input("Пароль", model.Password);
        password.PasswordChar = '*';
        var error = Text("", 13, "dangerText");
        error.IsVisible = false;
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        Button submit = null!;
        void ShowError(string message)
        {
            error.Text = message;
            error.IsVisible = message.Length > 0;
        }
        submit = Primary("Зарегистрироваться", async () =>
        {
            if (!submit.IsEnabled)
                return;
            var login = (username.Text ?? "").Trim();
            var secret = password.Text ?? "";
            var validation = RegistrationError(login, secret);
            if (validation is { } problem)
            {
                ShowError(problem);
                (login.Length is < 1 or > 256 || !IsRegistrationLogin(login) ? username : password).Focus();
                return;
            }

            submit.IsEnabled = false;
            ShowError("");
            try
            {
                await Authenticate(model.ServerUrl, login, secret, true);
            }
            catch (ApiResponseException response)
            {
                ShowError(response.Message);
            }
            catch (HttpRequestException exception)
            {
                ClientDiagnostics.Record("Registration", exception);
                ShowError("Сервер недоступен. Проверьте подключение и повторите попытку.");
            }
            catch (Exception exception)
            {
                ClientDiagnostics.Record("Registration", exception);
                ShowError("Не удалось завершить регистрацию. Попробуйте войти с указанным логином.");
            }
            finally
            {
                submit.IsEnabled = true;
            }
        });
        username.TextChanged += (_, _) => ShowError("");
        password.TextChanged += (_, _) => ShowError("");
        return ShowDialog("Создать аккаунт", Column(
            Field("Логин (имя пользователя)", username),
            Text("Вход по электронной почте недоступен. Друзья смогут найти и добавить вас по @логину.", 13, "muted"),
            Field("Пароль", password), error, submit), 400);
    }

    internal static string? RegistrationError(string login, string password) => login.Length switch
    {
        0 => "Введите логин.",
        > 256 => "Логин слишком длинный. Максимум — 256 символов.",
        _ when !IsRegistrationLogin(login) =>
            "В логине можно использовать латинские буквы, цифры, точку, дефис и подчёркивание.",
        _ when password.Length < 8 => "Пароль должен содержать не менее 8 символов.",
        _ => null,
    };

    private static bool IsRegistrationLogin(string login) =>
        login.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');

    private Task ShowLoginSettings()
    {
        var settings = Column(
            IconButton("PaletteOutlined", "Оформление", () => Run(ShowThemeEditor))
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
        var request = ++loginServerRequest;
        var address = model.ServerUrl;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await using var transport = new MessengerClient(address);
            var info = await transport.PublicGet<ServerInfo>("api/server", timeout.Token);
            if (!showingLogin || loginView?.DataContext != model || request != loginServerRequest || address != model.ServerUrl)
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
            if (!showingLogin || loginView?.DataContext != model || request != loginServerRequest || address != model.ServerUrl)
                return;
            model.Hint = "Сервер недоступен. Проверьте адрес подключения.";
            model.AllowRegistration = false;
        }
    }
}
