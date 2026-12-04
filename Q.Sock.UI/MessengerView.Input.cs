using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private IInputPane? inputPane;
    private TopLevel? inputTopLevel;
    private ContextMenu? openContextMenu;
    private Func<Task>? closeMessageSearch;

    private void OnBackRequested(object? sender, RoutedEventArgs args) => args.Handled = Back();

    private bool Back()
    {
        if (keyboardBounds.Height > 0 && inputTopLevel?.FocusManager?.GetFocusedElement() is TextBox)
        {
            Focusable = true;
            Focus();
        }
        else if (openContextMenu?.IsOpen == true)
            openContextMenu.Close();
        else if (dialog is not null)
            CloseDialog();
        else if (callOverlay?.IsVisible == true && !EmbeddedCall)
            _ = MinimizeCall();
        else if (searchingMessages && closeMessageSearch is { } closeSearch)
            _ = Run(closeSearch);
        else if (navigationSearchOpen && (!showConversation || navigationSearch.IsKeyboardFocusWithin))
            SetNavigationSearch(false);
        else if (Bounds.Width < 1100 && showConversation && selectedChat is { Type: not "direct" } &&
                 Views.WorkspaceView.ShowsMembers(Bounds.Width, membersOpen))
            _ = ToggleMembers();
        else if (Bounds.Width < 760 && showConversation)
            ReturnToNavigation();
        else if (Bounds.Width < 760 && selectedGuild is not null)
            _ = NavigateTo("Пространства");
        else
            return false;
        return true;
    }

    private void ReturnToNavigation()
    {
        showConversation = false;
        UpdateLayoutMode();
        RestoreNavigationScroll();
    }
    private Rect keyboardBounds;
    private double keyboardOverlap;

    private Size ContentViewport => new(Bounds.Width, Math.Max(0, Bounds.Height - keyboardOverlap));

    private void AttachInputPane()
    {
        inputTopLevel = TopLevel.GetTopLevel(this);
        if (inputTopLevel is not null)
            inputTopLevel.BackRequested += OnBackRequested;
        inputPane = inputTopLevel?.InputPane;
        if (inputPane is null)
            return;
        keyboardBounds = inputPane.OccludedRect;
        inputPane.StateChanged += InputPaneChanged;
        UpdateInputViewport();
    }

    private void DetachInputPane()
    {
        if (inputPane is not null)
            inputPane.StateChanged -= InputPaneChanged;
        inputPane = null;
        if (inputTopLevel is not null)
            inputTopLevel.BackRequested -= OnBackRequested;
        inputTopLevel = null;
        keyboardBounds = default;
        keyboardOverlap = 0;
        root.Margin = default;
    }

    private void InputPaneChanged(object? sender, InputPaneStateEventArgs args)
    {
        keyboardBounds = args.NewState == InputPaneState.Open ? args.EndRect : default;
        UpdateInputViewport();
        RevealFocusedInput();
    }

    private void UpdateInputViewport()
    {
        var top = TopLevel.GetTopLevel(this);
        var origin = top is null ? null : this.TranslatePoint(default, top);
        var androidResizesWindow = OperatingSystem.IsAndroid() && !OperatingSystem.IsAndroidVersionAtLeast(35);
        keyboardOverlap = browserOrigin is null && !androidResizesWindow && keyboardBounds.Height > 0 && origin is { } point
            ? Math.Clamp(point.Y + Bounds.Height - keyboardBounds.Top, 0, Bounds.Height)
            : 0;
        root.Margin = new Thickness(0, 0, 0, keyboardOverlap);
        UpdateLayoutMode();
        if (androidResizesWindow && keyboardBounds.Height > 0)
            RevealFocusedInput();
    }

    private bool MessageScrollAtEnd() =>
        messageScroll.Extent.Height - messageScroll.Viewport.Height - messageScroll.Offset.Y <= 32;

    private void MaintainMessageScrollOnBrowserResize(object? sender, ScrollChangedEventArgs args)
    {
        if (browserOrigin is null || args.ViewportDelta.Y == 0 || !messageInput.IsKeyboardFocusWithin)
            return;
        var previousDistance = messageScroll.Extent.Height - args.ExtentDelta.Y
            - (messageScroll.Viewport.Height - args.ViewportDelta.Y)
            - (messageScroll.Offset.Y - args.OffsetDelta.Y);
        if (previousDistance <= 32)
            messageScroll.ScrollToEnd();
    }

    private void InputFocused(object? sender, RoutedEventArgs args)
    {
        if (args.Source is TextBox && keyboardBounds.Height > 0)
            RevealFocusedInput();
    }

    private void RevealFocusedInput() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (keyboardBounds.Height > 0 &&
                TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox field)
                field.BringIntoView();
        }, DispatcherPriority.Background);
}
