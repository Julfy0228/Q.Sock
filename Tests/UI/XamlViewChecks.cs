using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Q.Sock.Core;
using Q.Sock.UI;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;

namespace Q.Sock.Tests.UI;

internal static class XamlViewChecks
{
    public static void Run()
    {
        CheckLoginBindings();
        CheckRegistrationValidation();
        CheckCodePreview();
        CheckKeyboardFocus();
        CheckSettingsBindings();
        CheckDeviceSessionConfirmation();
        CheckAppearanceBindings();
        CheckWorkspaceLayout();
        CheckLongPressMenu();
        CheckMenuIconColor();
        Console.WriteLine(
            "PASS: XAML login bindings and Enter, saved accounts, settings commands and rotation, theme editing and live resources, adaptive workspace."
        );
    }

    private static void CheckRegistrationValidation()
    {
        Check(MessengerView.RegistrationError("", "password") == "Введите логин.",
            "Пустой логин должен объясняться в форме регистрации.");
        Check(MessengerView.RegistrationError("user@example.test", "password") is not null,
            "Адрес почты не должен проходить проверку имени пользователя.");
        Check(MessengerView.RegistrationError("valid_name-1", "abc") is not null &&
              MessengerView.RegistrationError("valid.name-1", "abcd") is null,
            "Проверка формы должна поддерживать допустимые логины и длину пароля.");
    }

    private static void CheckCodePreview()
    {
        const string example = "print(\"\x60\x60\x60\")\n\x60\x60\x60\nprint(42)\n";
        var view = MarkdownView.CodeBlock(example, "python");
        var text = view.GetVisualDescendants().OfType<SelectableTextBlock>().Single();
        Check(string.Concat(text.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)) == example,
            "Предпросмотр должен сохранять строки исходника, включая разделители Markdown.");
        var copy = view.GetVisualDescendants().OfType<Button>().Single();
        Check(Grid.GetColumn(copy) == 1 && AutomationProperties.GetName(copy) == "Копировать код",
            "Кнопка копирования должна находиться справа от языка блока.");
    }

    private static void CheckKeyboardFocus()
    {
        var control = new Button { Content = "Микрофон", Width = 40, Height = 40 };
        control.Classes.Add("call-control");
        var edit = new Button { Content = "Редактировать" };
        var actions = new StackPanel { Children = { edit } };
        actions.Classes.Add("message-actions");
        var row = new Border { Child = actions };
        row.Classes.Add("message-row");

        WithWindow(new StackPanel { Children = { control, row } }, window =>
        {
            foreach (var dark in new[] { false, true })
            {
                window.RequestedThemeVariant = dark ? Avalonia.Styling.ThemeVariant.Dark : Avalonia.Styling.ThemeVariant.Light;
                MessengerStyles.ApplyPalette((Border)window.Content!, MessengerTheme.Standard(dark));
                Check(control.Focus(NavigationMethod.Tab), "Кнопка звонка должна получать фокус с клавиатуры.");
                Dispatcher.UIThread.RunJobs();
                var presenter = control.GetVisualDescendants().OfType<ContentPresenter>().Single();
                Check(control.FocusAdorner is null && presenter.BorderThickness == new Thickness(2) &&
                      presenter.Bounds.Size == control.Bounds.Size,
                    "Рамка должна совпадать с границами одной кнопки звонка.");
                Check(actions.Opacity == 0, "Действия сообщения скрываются после ухода фокуса.");
                Check(edit.Focus(NavigationMethod.Tab), "Действия сообщения должны быть доступны с клавиатуры.");
                Dispatcher.UIThread.RunJobs();
                Check(actions.Opacity == 1, "Действие сообщения должно появиться при получении фокуса.");
            }
        });
    }

    private static void CheckLoginBindings()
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
        WithWindow(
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
                Check(
                    loginCount == 1 && received == "BindingCheck:test-password",
                    "Вход по Enter потерял значения полей."
                );
                var visibility = view.FindControl<Button>("PasswordVisibility")!;
                Check(password.PasswordChar == '*', "Пароль должен быть скрыт при открытии входа.");
                visibility.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Check(
                    password.RevealPassword && password.PasswordChar == '*' && password.Text == "test-password" &&
                        password.IsFocused && AutomationProperties.GetName(visibility) == "Скрыть пароль",
                    "Показ пароля должен сохранять текст, фокус и подпись кнопки."
                );
                visibility.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Check(!password.RevealPassword && password.PasswordChar == '*', "Повторное нажатие должно скрывать пароль.");
                view.SetViewport(new(390, 740));
                Check(Button(view, "Войти").HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Stretch,
                    "На узком экране кнопка входа должна занимать ширину формы.");
                view.SetViewport(new(1000, 740));
                Check(Button(view, "Войти").HorizontalAlignment == Avalonia.Layout.HorizontalAlignment.Center,
                    "На широком экране кнопка входа должна быть по центру формы.");
                var register = Button(view, "Создать аккаунт");
                Check(!register.IsVisible, "Регистрация должна зависеть от политики сервера.");
                model.AllowRegistration = true;
                Dispatcher.UIThread.RunJobs();
                Check(register.IsVisible, "Изменение политики не обновило XAML.");
                Button(view, "Аккаунт проверки").Command!.Execute(null);
                Check(savedCount == 1, "Команда сохранённого аккаунта не привязалась.");
                var custom = new MessengerTheme();
                custom.Colors["accent"] = "#A12345";
                MessengerStyles.ApplyPalette((Border)window.Content!, custom);
                Dispatcher.UIThread.RunJobs();
                Check(
                    ((ISolidColorBrush)Button(view, "Войти").Background!).Color
                        == Color.Parse("#A12345"),
                    "XAML должен сохранять пользовательскую палитру."
                );
                var logo = view.FindControl<Control>("LoginLogo")!;
                view.SetViewport(new(390, 600));
                Check(logo.Width == 38 && logo.Height == 38, "На низком экране логотип должен уменьшаться.");
                view.SetViewport(new(390, 740));
                Check(logo.Width == 54 && logo.Height == 54, "При достаточной высоте возвращается обычный размер логотипа.");
            }
        );
        var browser = new LoginView { DataContext = new LoginViewModel { ShowServer = false } };
        WithWindow(
            browser,
            _ =>
                Check(
                    !browser.FindControl<TextBox>("ServerUrlInput")!.IsEffectivelyVisible,
                    "В браузере не должно быть выбора сервера."
                )
        );
    }

    private static void CheckSettingsBindings()
    {
        var removed = 0;
        var rotationCount = 0;
        var model = new SettingsViewModel { ShowRotation = true, AllowRotation = true };
        model.RotationChanged += (_, _) => rotationCount++;
        var view = new SettingsView { DataContext = model };
        WithWindow(
            view,
            _ =>
            {
                model.Accounts.Add(
                    new(
                        "Сохранённый аккаунт",
                        new(() => Task.CompletedTask),
                        new(() =>
                        {
                            removed++;
                            return Task.CompletedTask;
                        })
                    )
                );
                Dispatcher.UIThread.RunJobs();
                view.UpdateLayout();
                Button(view, "Удалить сохранённый вход").Command!.Execute(null);
                var rotation = view.GetVisualDescendants().OfType<ToggleSwitch>().Single();
                Check(Equals(rotation.OnContent, "Вкл") && Equals(rotation.OffContent, "Выкл"),
                    "У переключателей должны быть русские подписи состояний.");
                rotation.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Check(
                    removed == 1,
                    "Динамическая команда аккаунта потеряна."
                );
                Check(
                    !model.AllowRotation && rotationCount == 1,
                    "Переключатель поворота не обновляет модель."
                );
                Check(
                    !view.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "Оформление")),
                    "В общих настройках появилась дублирующая кнопка оформления."
                );
            }
        );
    }

    private static void CheckAppearanceBindings()
    {
        MessengerTheme? applied = null;
        var cancelled = false;
        var model = new AppearanceViewModel(
            new MessengerTheme(),
            theme =>
            {
                applied = MessengerTheme.Parse(theme.Export());
                return Task.CompletedTask;
            },
            () =>
            {
                cancelled = true;
                return Task.CompletedTask;
            }
        );
        var view = new AppearanceView { DataContext = model };
        WithWindow(
            view,
            _ =>
            {
                var title = view.GetVisualDescendants().OfType<TextBox>()
                    .Single(input => AutomationProperties.GetName(input) == "Название темы");
                var colors = view.GetVisualDescendants().OfType<ColorView>().ToArray();
                Check(colors.Length == 6 && colors.All(color => !color.IsAlphaEnabled && !color.IsVisible),
                    "Для шести цветов нужны сворачиваемые палитры без прозрачности.");
                title.Text = "  Проверка привязки  ";
                var background = colors.Single(color => AutomationProperties.GetName(color) == "Фон");
                view.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(toggle => AutomationProperties.GetName(toggle) == "Фон").IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Check(background.IsVisible && background.IsHexInputVisible,
                    "В выбранной палитре должны быть видны цвет и HEX.");
                background.Color = Color.Parse("#123456");
                Dispatcher.UIThread.RunJobs();
                Button(view, "Сохранить копию").Command!.Execute(null);
                Check(
                    applied?.Name == "Проверка привязки"
                        && applied.Colors["background"] == "#123456",
                    "Редактор отправил старые значения темы."
                );
                Button(view, "Отмена").Command!.Execute(null);
                Check(cancelled, "Команда отмены редактирования темы не подключена.");
            }
        );
    }

    private static void CheckWorkspaceLayout()
    {
        var view = new WorkspaceView();
        var sidebar = view.FindControl<Border>("SidebarPanel")!;
        var members = view.FindControl<Border>("MembersPanel")!;
        var conversationFrame = view.FindControl<Grid>("ConversationFrame")!;
        WithWindow(
            view,
            window =>
            {
                void Arrange(double width, bool showingConversation, bool directChat, bool? membersOpen = null)
                {
                    window.Width = width;
                    view.SetLayout(width, showingConversation, directChat, membersOpen);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                Arrange(390, false, false);
                Check(
                    sidebar.IsEffectivelyVisible && sidebar.Bounds.Width == view.Workspace.Bounds.Width,
                    "Список чатов должен занимать всю ширину узкого окна."
                );
                view.SidebarTitle.IsVisible = true;
                var heading = view.FindControl<Grid>("SidebarHeading")!;
                var searchButton = view.FindControl<Button>("OpenSidebarSearch")!;
                Point? headingPosition = null;
                foreach (var section in new[] { "Чаты", "Пространства", "Звонки", "Профиль" })
                {
                    var hasSearch = section is "Чаты" or "Пространства";
                    view.SidebarTitle.Text = section;
                    view.SetActions(hasSearch ? new Button { Content = "+" } : null);
                    view.SetLayout(390, false, false, navigationCanSearch: hasSearch);
                    window.UpdateLayout();
                    var currentPosition = view.SidebarTitle.TranslatePoint(default, sidebar);
                    headingPosition ??= currentPosition;
                    Check(currentPosition == headingPosition && currentPosition is not null,
                        $"Заголовок «{section}» сместился.");
                    Check(searchButton.IsVisible == hasSearch && !view.SearchBackground.IsVisible,
                        $"Поиск в разделе «{section}» должен быть свёрнут.");
                }
                view.SetLayout(390, false, false, navigationCanSearch: true, navigationSearchOpen: true);
                Check(!heading.IsVisible && view.SearchBackground.IsVisible && Grid.GetRow(view.SearchBackground) == 0,
                    "Раскрытый поиск должен заменять заголовок.");
                view.SetLayout(1280, false, false, navigationCanSearch: true);
                Check(heading.IsVisible && searchButton.IsVisible && !view.SearchBackground.IsVisible,
                    "На широком экране поиск должен открываться по кнопке в заголовке.");
                view.SetLayout(1280, false, false, navigationCanSearch: true, navigationSearchOpen: true);
                Check(!heading.IsVisible && view.SearchBackground.IsVisible && Grid.GetRow(view.SearchBackground) == 0,
                    "На широком экране раскрытый поиск тоже должен заменять заголовок.");
                view.SetActions(null);
                Arrange(390, true, false);
                Check(
                    !sidebar.IsVisible
                        && view.Conversation.IsEffectivelyVisible
                        && conversationFrame.Bounds.Width == view.Workspace.Bounds.Width,
                    "В узком окне переписка должна заменять список."
                );
                Arrange(1280, true, false);
                Check(
                    members.IsVisible
                        && sidebar.Bounds.Right == conversationFrame.Bounds.Left
                        && conversationFrame.Bounds.Right == members.Bounds.Left
                        && members.Bounds.Right == view.Workspace.Bounds.Width,
                    "В широком окне чат должен быть между каналами и участниками."
                );
                var left = view.FindControl<GridSplitter>("SidebarSplitter")!;
                var right = view.FindControl<GridSplitter>("DetailsSplitter")!;
                Check(left.IsEffectivelyVisible && right.IsEffectivelyVisible,
                    "Границы обеих панелей должны быть доступны в широком окне.");
                var initialSidebar = sidebar.Bounds.Width;
                var initialMembers = members.Bounds.Width;
                Drag(left, 36);
                Drag(right, -30);
                Arrange(850, true, false);
                Check(!left.IsVisible && !right.IsVisible, "В среднем окне разделители должны скрываться.");
                Arrange(1280, true, false);
                Check(sidebar.Bounds.Width == initialSidebar + 36 && members.Bounds.Width == initialMembers + 30,
                    "Перетаскивание и сужение окна должны сохранять размеры панелей.");
                var callDock = view.FindControl<ContentControl>("CallDockHost")!;
                view.SetCallDock(new Border { Height = 50 });
                Arrange(1280, true, false);
                Check(callDock.IsVisible && callDock.Bounds.Left == sidebar.Bounds.Left
                    && callDock.Bounds.Top == sidebar.Bounds.Bottom,
                    "Свёрнутый звонок должен занимать своё место под навигацией.");
                Drag(left, -sidebar.Bounds.Width);
                Arrange(1280, true, true);
                Check(!sidebar.IsVisible && left.IsVisible && callDock.Bounds.Left == 0,
                    $"Список личных чатов должен закрываться краем, а звонок оставаться в левой панели. Настройки: {view.Panels}, ширина: {sidebar.Bounds.Width}, край: {left.IsVisible}, звонок: {callDock.Bounds}, колонка: {Grid.GetColumn(callDock)}, рельса: {view.Workspace.ColumnDefinitions[0].ActualWidth}.");
                Drag(left, 235);
                Arrange(1280, true, true);
                Check(sidebar.IsVisible && sidebar.Bounds.Width == 235,
                    "Закрытый список должен открываться тем же краем.");
                Arrange(390, true, true);
                Check(callDock.Bounds.Top == conversationFrame.Bounds.Bottom && callDock.Bounds.Width == view.Workspace.Bounds.Width,
                    "На телефоне панель звонка должна стоять под перепиской.");
                view.SetCallDock(null);
                Arrange(1280, true, false);
                void Drag(GridSplitter splitter, double delta)
                {
                    var start = splitter.TranslatePoint(new Point(3, 10), window)!.Value;
                    window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(start + new Vector(delta, 0), RawInputModifiers.LeftMouseButton);
                    window.MouseUp(start + new Vector(delta, 0), MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                view.Activity.IsVisible = true;
                view.SetLayout(1280, true, false, profilePage: true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Check(sidebar.IsVisible && !view.Conversation.IsEffectivelyVisible && !members.IsVisible &&
                    view.Activity.Bounds.Left >= sidebar.Bounds.Right && view.Activity.Bounds.Width >= 400,
                    "Страница профиля должна открываться в рабочей области рядом с навигацией.");
                view.Activity.IsVisible = false;

                Arrange(1280, true, true);
                Check(
                    !members.IsVisible
                        && conversationFrame.Bounds.Right == view.Workspace.Bounds.Width,
                    "В личном чате не должно оставаться места под панель участников."
                );
                Arrange(760, false, false);
                Check(
                    sidebar.IsEffectivelyVisible && !view.FindControl<Border>("BottomBar")!.IsVisible,
                    "Граница адаптивности изменилась."
                );
                Arrange(390, true, false, true);
                Check(
                    members.IsEffectivelyVisible && !view.Conversation.IsEffectivelyVisible
                        && members.Bounds.Width == view.Workspace.Bounds.Width,
                    "На телефоне список участников должен заменять переписку."
                );
                Arrange(1280, true, false, false);
                Check(
                    !members.IsVisible && conversationFrame.Bounds.Right == view.Workspace.Bounds.Width,
                    "Закрытая панель не должна занимать место."
                );
            }
        );
    }

    private static void CheckDeviceSessionConfirmation()
    {
        var revoked = 0;
        var row = MessengerView.DeviceSessionRow("Android · Test", "localhost:5211", "02.12.2026 10:25",
            "PhoneAndroid", () =>
            {
                revoked++;
                return Task.CompletedTask;
            });
        WithWindow(row, _ =>
        {
            var confirm = Button(row, "Завершить");
            Check(!confirm.IsEffectivelyVisible, "Опасная команда требует подтверждения.");
            Button(row, "Завершить сессию").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Check(revoked == 0 && confirm.IsEffectivelyVisible, "Первое нажатие только показывает подтверждение.");
            Button(row, "Отмена").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Check(!confirm.IsEffectivelyVisible && revoked == 0, "Отмена закрывает подтверждение.");
            Button(row, "Завершить сессию").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            confirm.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
            Check(revoked == 1, "Подтверждение завершает выбранный сеанс один раз.");
        });
    }

    private static void CheckMenuIconColor()
    {
        var item = new MenuItem { Header = "Удалить" };
        MessengerView.SetMenuIcon(item, "DeleteOutlineOutlined");
        var header = (StackPanel)item.Header!;
        var icon = header.Children.OfType<MaterialIcon>().Single();
        var label = header.Children.OfType<TextBlock>().Single();
        label.Foreground = Brushes.Red;
        Check(Equals(icon.Foreground, Brushes.Red), "Значок должен брать цвет текста пункта меню.");
        label.Foreground = Brushes.Gray;
        Check(Equals(icon.Foreground, Brushes.Gray), "Значок должен обновляться при смене цвета пункта.");
    }

    private static void CheckLongPressMenu()
    {
        var row = new Border
        {
            Background = Brushes.Transparent,
            Child = new SelectableTextBlock { Text = "Сообщение для проверки удержания" },
        };
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Header = "Изменить" });
        row.ContextMenu = menu;
        MessengerView.AttachAndroidMenuGesture(row, menu);
        WithWindow(row, window =>
        {
            var point = new Point(20, 10);
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check(!menu.IsOpen, "Короткое касание не должно открывать меню.");

            window.MouseDown(point, MouseButton.Left);
            window.MouseMove(point + new Vector(30, 0), RawInputModifiers.LeftMouseButton);
            window.MouseUp(point + new Vector(30, 0), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check(!menu.IsOpen, "Прокрутка или выделение не должны открывать меню.");

            window.MouseDown(point, MouseButton.Left);
            Thread.Sleep(520);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Check(menu.IsOpen, "Удержание над текстом должно открыть меню после отпускания.");
            menu.Close();
        });
    }

    private static Button Button(Control view, string label) =>
        view.GetVisualDescendants()
            .OfType<Button>()
            .Single(button => Equals(button.Content, label) || AutomationProperties.GetName(button) == label);

    private static void WithWindow(Control content, Action<Window> action)
    {
        var host = new Border { Child = content };
        host.Styles.Add(new MessengerStyles());
        MessengerStyles.ApplyPalette(host, new MessengerTheme());
        var window = new Window
        {
            Width = 560,
            Height = 1000,
            Content = host,
        };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            action(window);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
