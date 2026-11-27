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
    private Rect keyboardBounds;
    private double keyboardOverlap;

    private Size ContentViewport => new(Bounds.Width, Math.Max(0, Bounds.Height - keyboardOverlap));

    private void AttachInputPane()
    {
        inputPane = TopLevel.GetTopLevel(this)?.InputPane;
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
        keyboardOverlap = !androidResizesWindow && keyboardBounds.Height > 0 && origin is { } point
            ? Math.Clamp(point.Y + Bounds.Height - keyboardBounds.Top, 0, Bounds.Height)
            : 0;
        root.Margin = new Thickness(0, 0, 0, keyboardOverlap);
        UpdateLayoutMode();
        if (androidResizesWindow && keyboardBounds.Height > 0)
            RevealFocusedInput();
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
