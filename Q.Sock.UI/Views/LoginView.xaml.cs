using Avalonia;
using Avalonia.Automation;
using Avalonia.Layout;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Q.Sock.UI.ViewModels;

namespace Q.Sock.UI.Views;

public partial class LoginView : UserControl
{
    public LoginView()
    {
        InitializeComponent();
        if (OperatingSystem.IsAndroid()) PasswordVisibility.Focusable = false;
        HelpIcon.Content = new MaterialIcon("HelpOutlined", 18);
        SettingsIcon.Content = new MaterialIcon("SettingsOutlined", 18);
        UpdatePasswordVisibilityButton();
        ViewPreview.Configure(this);
        if (Design.IsDesignMode)
            DataContext = new LoginViewModel();
        SizeChanged += (_, _) => SetViewport(Bounds.Size);
        if (!OperatingSystem.IsAndroid() && !OperatingSystem.IsBrowser())
            AttachedToVisualTree += (_, _) =>
                Dispatcher.UIThread.Post(() => UserNameInput.Focus(), DispatcherPriority.Input);
    }

    public void SetViewport(Size size)
    {
        Viewport.MinHeight = Math.Max(0, size.Height);
        var compact = size.Height < 650;
        var shortScreen = size.Height < 560;
        Form.VerticalAlignment = size.Height < 460 ? VerticalAlignment.Top : VerticalAlignment.Center;
        if (OperatingSystem.IsBrowser() && size.Height < 510 &&
            TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox field &&
            this.IsVisualAncestorOf(field))
            Dispatcher.UIThread.Post(() => field.BringIntoView(), DispatcherPriority.Background);
        Form.Width = Math.Min(342, Math.Max(0, size.Width - (compact ? 32 : 48)));
        Form.Spacing = shortScreen ? 4 : compact ? 5 : 9;
        Form.Margin = new Thickness(compact ? 12 : 18, compact ? 6 : 14);
        LoginLogo.Width = LoginLogo.Height = shortScreen ? 30 : compact ? 38 : 54;
        LoginCaption.IsVisible = !compact;
        LoginSupportText.IsVisible = !shortScreen;
        LoginButton.HorizontalAlignment = size.Width < 600
            ? HorizontalAlignment.Stretch
            : HorizontalAlignment.Center;
        LoginButton.MinWidth = Math.Min(160, Form.Width);
    }

    public void FocusPassword() =>
        Dispatcher.UIThread.Post(() => PasswordInput.Focus(), DispatcherPriority.Input);

    private void TogglePasswordVisibility(object? sender, RoutedEventArgs args)
    {
        PasswordInput.RevealPassword = !PasswordInput.RevealPassword;
        if (!PasswordInput.IsFocused) PasswordInput.Focus();
        UpdatePasswordVisibilityButton();
    }

    private void UpdatePasswordVisibilityButton()
    {
        var hidden = !PasswordInput.RevealPassword;
        var label = hidden ? "Показать пароль" : "Скрыть пароль";
        PasswordVisibility.Content = new MaterialIcon(hidden ? "Visibility" : "VisibilityOff", 20);
        AutomationProperties.SetName(PasswordVisibility, label);
        ToolTip.SetTip(PasswordVisibility, label);
    }

    private async void ServerLostFocus(object? sender, RoutedEventArgs args)
    {
        if (DataContext is LoginViewModel model)
            await model.RefreshServerCommand.ExecuteAsync();
    }

    private async void PasswordKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter || DataContext is not LoginViewModel model)
            return;
        args.Handled = true;
        await model.LoginCommand.ExecuteAsync();
    }
}
