using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.UI;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;
using Avalonia.Automation;
using Avalonia.VisualTree;
using Avalonia.Media;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class LoginViewTests
{
    [Test]
    [AvaloniaTest]
    public void LoginBindingsSubmitOnEnterAndReportSession()
    {
        var loginCount = 0;
        var savedCount = 0;
        var received = "";
        var model = new LoginViewModel(login: input =>
        {
            loginCount++;
            received = input.UserName + ":" + input.Password;
            return Task.CompletedTask;
        })
        {
            ServerUrl = "https://example.test",
            AllowRegistration = false,
        };
        model.SavedAccounts.Add(
            new(
                "Аккаунт проверки",
                new(() =>
                {
                    savedCount++;
                    return Task.CompletedTask;
                })
            )
        );
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            window =>
            {
                var username = view.FindControl<TextBox>("UserNameInput")!;
                var password = view.FindControl<TextBox>("PasswordInput")!;
                username.Text = "BindingCheck";
                password.Text = "test-password";
                Dispatcher.UIThread.RunJobs();
                password.RaiseEvent(
                    new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter }
                );
                Assert.That(loginCount, Is.EqualTo(1), "Вход по Enter потерял значения полей.");
                Assert.That(received, Is.EqualTo("BindingCheck:test-password"),
                    "Вход по Enter потерял значения полей.");
            }
        );
        Assert.That(savedCount, Is.EqualTo(0));
    }

    [Test]
    [AvaloniaTest]
    public void PasswordVisibilityKeepsTextFocusAndTogglesBack()
    {
        var model = new LoginViewModel { ServerUrl = "https://example.test", AllowRegistration = false };
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                var password = view.FindControl<TextBox>("PasswordInput")!;
                var visibility = view.FindControl<Button>("PasswordVisibility")!;
                password.Text = "test-password";
                Dispatcher.UIThread.RunJobs();

                Assert.That(password.PasswordChar, Is.EqualTo('*'),
                    "Пароль должен быть скрыт при открытии входа.");
                visibility.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.That(
                    password.RevealPassword && password.PasswordChar == '*' &&
                        password.Text == "test-password" && password.IsFocused &&
                        AutomationProperties.GetName(visibility) == "Скрыть пароль",
                    "Показ пароля должен сохранять текст, фокус и подпись кнопки."
                );
                visibility.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.That(!password.RevealPassword && password.PasswordChar == '*',
                    "Повторное нажатие должно скрывать пароль.");
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void LoginButtonAdaptsToNarrowAndWideScreens()
    {
        var model = new LoginViewModel { ServerUrl = "https://example.test", AllowRegistration = false };
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                view.SetViewport(new(390, 740));
                Assert.That(UiTestExtensions.Button(view, "Войти").HorizontalAlignment,
                    Is.EqualTo(Avalonia.Layout.HorizontalAlignment.Stretch),
                    "На узком экране кнопка входа должна занимать ширину формы.");
                view.SetViewport(new(1000, 740));
                Assert.That(UiTestExtensions.Button(view, "Войти").HorizontalAlignment,
                    Is.EqualTo(Avalonia.Layout.HorizontalAlignment.Center),
                    "На широком экране кнопка входа должна быть по центру формы.");
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void RegistrationAvailabilityFollowsServerPolicy()
    {
        var model = new LoginViewModel { ServerUrl = "https://example.test", AllowRegistration = false };
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                var register = UiTestExtensions.Button(view, "Создать аккаунт");
                Assert.That(register.IsVisible, Is.False, "Регистрация должна зависеть от политики сервера.");
                model.AllowRegistration = true;
                Dispatcher.UIThread.RunJobs();
                Assert.That(register.IsVisible, Is.True, "Изменение политики не обновило XAML.");
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void SavedAccountCommandIsBound()
    {
        var savedCount = 0;
        var model = new LoginViewModel(login: _ => Task.CompletedTask)
        {
            ServerUrl = "https://example.test",
            AllowRegistration = false,
        };
        model.SavedAccounts.Add(
            new("Аккаунт проверки", new(() =>
            {
                savedCount++;
                return Task.CompletedTask;
            }))
        );
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                Dispatcher.UIThread.RunJobs();
                UiTestExtensions.Button(view, "Аккаунт проверки").Command!.Execute(null);
                Assert.That(savedCount, Is.EqualTo(1), "Команда сохранённого аккаунта не привязалась.");
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void CustomPaletteIsAppliedToLoginButton()
    {
        var model = new LoginViewModel { ServerUrl = "https://example.test", AllowRegistration = false };
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            window =>
            {
                var custom = new MessengerTheme();
                custom.Colors["accent"] = "#A12345";
                MessengerStyles.ApplyPalette((Border)window.Content!, custom);
                Dispatcher.UIThread.RunJobs();
                Assert.That(
                    ((ISolidColorBrush)UiTestExtensions.Button(view, "Войти").Background!).Color,
                    Is.EqualTo(Color.Parse("#A12345")),
                    "XAML должен сохранять пользовательскую палитру."
                );
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void LogoShrinksOnLowScreenAndRestores()
    {
        var model = new LoginViewModel { ServerUrl = "https://example.test", AllowRegistration = false };
        var view = new LoginView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                var logo = view.FindControl<Control>("LoginLogo")!;
                view.SetViewport(new(390, 600));
                Assert.That(logo.Width == 38 && logo.Height == 38,
                    "На низком экране логотип должен уменьшаться.");
                view.SetViewport(new(390, 740));
                Assert.That(logo.Width == 54 && logo.Height == 54,
                    "При достаточной высоте возвращается обычный размер логотипа.");
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void BrowserLoginHidesServerSelection()
    {
        var browser = new LoginView { DataContext = new LoginViewModel { ShowServer = false } };
        UiTestExtensions.WithWindow(
            browser,
            _ => Assert.That(
                !browser.FindControl<TextBox>("ServerUrlInput")!.IsEffectivelyVisible,
                "В браузере не должно быть выбора сервера."
            )
        );
    }

    /// <summary>
    /// Проверка требований ТЗ к длине пароля в форме регистрации: минимум 8 символов,
    /// синхронизировано с серверной политикой (Q.Sock.Server/Program.cs, RequiredLength = 8).
    /// </summary>
    [Test]
    [AvaloniaTest]
    public void RegistrationFormFollowsServerPasswordMinimum()
    {
        Assert.That(MessengerView.RegistrationError("", "password"), Is.EqualTo("Введите логин."),
            "Пустой логин должен объясняться в форме регистрации.");
        Assert.That(MessengerView.RegistrationError("user@example.test", "password"), Is.Not.Null,
            "Адрес почты не должен проходить проверку имени пользователя.");

        Assert.That(MessengerView.RegistrationError("valid_name-1", "abc"), Is.Not.Null,
            "Проверка формы должна поддерживать допустимые логины и длину пароля.");

        Assert.That(
            MessengerView.RegistrationError("valid.name-1", ""),
            Is.Not.Null,
            "Пустой пароль должен отклоняться формой регистрации."
        );

        Assert.That(
            MessengerView.RegistrationError("valid.name-1", "1234567"),
            Is.EqualTo("Пароль должен содержать не менее 8 символов."),
            "Пароль из 7 символов должен отклоняться, а сервер требует не менее 8."
        );

        Assert.That(MessengerView.RegistrationError("valid.name-1", "12345678"), Is.Null,
            "Допустимый пароль из 8 символов должен проходить проверку формы.");
        Assert.That(MessengerView.RegistrationError("valid.name-1", "1234567"), Is.Not.Null,
            "Пароль из 7 символов не должен приниматься формой регистрации."
        );
    }
}
