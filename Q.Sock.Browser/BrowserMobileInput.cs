using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Q.Sock.Browser;

public static partial class BrowserMobileInput
{
    private static TextBox? field;
    private static int version;
    private static bool editing;

    internal static void Attach()
    {
        if (!MobileInputEnabled())
            return;
        InputElement.GotFocusEvent.AddClassHandler<TextBox>(Focus);
        InputElement.LostFocusEvent.AddClassHandler<TextBox>((input, _) => Detach(input));
    }

    private static void Focus(TextBox input, FocusChangedEventArgs args)
    {
        if (args.Source != input || input.IsReadOnly || !input.IsEffectivelyEnabled || field == input)
            return;
        if (field is { } previous)
            Detach(previous);
        field = input;
        version++;
        input.PropertyChanged += FieldChanged;
        input.LayoutUpdated += LayoutChanged;
        input.DetachedFromVisualTree += FieldDetached;
        Sync(input, activate: args.NavigationMethod is NavigationMethod.Pointer);
    }

    private static void Detach(TextBox input)
    {
        if (field != input)
            return;
        input.PropertyChanged -= FieldChanged;
        input.LayoutUpdated -= LayoutChanged;
        input.DetachedFromVisualTree -= FieldDetached;
        field = null;
        CloseMobileInput(version);
    }

    private static void FieldDetached(object? sender, VisualTreeAttachmentEventArgs args)
    {
        if (sender is TextBox input)
            Detach(input);
    }

    private static void FieldChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (!editing && sender is TextBox input && (args.Property == TextBox.TextProperty
            || args.Property == TextBox.SelectionStartProperty || args.Property == TextBox.SelectionEndProperty
            || args.Property == TextBox.RevealPasswordProperty || args.Property == TextBox.PasswordCharProperty))
        {
            // Settle all selection changes made by a single Avalonia pointer or keyboard event.
            Dispatcher.UIThread.Post(() =>
            {
                if (field == input)
                    Sync(input);
            }, DispatcherPriority.Input);
        }
    }

    private static void LayoutChanged(object? sender, EventArgs args)
    {
        if (field is { } input && TryBounds(input, out var bounds))
            PositionMobileInput(version, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    private static void Sync(TextBox input, bool activate = false)
    {
        if (!TryBounds(input, out var bounds))
            return;
        UpdateMobileInput(version, input.Text ?? "", input.SelectionStart, input.SelectionEnd,
            input.PasswordChar != '\0' && !input.RevealPassword, input.AcceptsReturn, input.MaxLength,
            bounds.X, bounds.Y, bounds.Width, bounds.Height, activate);
    }

    private static bool TryBounds(TextBox input, out Rect bounds)
    {
        bounds = default;
        if (TopLevel.GetTopLevel(input) is not { } top || input.TranslatePoint(default, top) is not { } point)
            return false;
        bounds = new Rect(point, input.Bounds.Size);
        return true;
    }

    [JSExport]
    public static void Apply(int target, string value, int start, int end, bool backward)
    {
        if (target != version || field is not { } input || input.IsReadOnly || !input.IsEffectivelyEnabled)
            return;
        editing = true;
        try
        {
            input.SetCurrentValue(TextBox.TextProperty, value);
            var length = input.Text?.Length ?? 0;
            input.CaretIndex = Math.Clamp(backward ? start : end, 0, length);
            input.SelectionStart = Math.Clamp(backward ? end : start, 0, length);
            input.SelectionEnd = Math.Clamp(backward ? start : end, 0, length);
        }
        finally
        {
            editing = false;
        }
    }

    [JSImport("mobileInputEnabled", "qsock")]
    private static partial bool MobileInputEnabled();

    [JSImport("updateMobileInput", "qsock")]
    private static partial void UpdateMobileInput(int target, string value, int start, int end,
        bool hidden, bool multiline, int maxLength, double x, double y, double width, double height, bool activate);

    [JSImport("positionMobileInput", "qsock")]
    private static partial void PositionMobileInput(int target, double x, double y, double width, double height);

    [JSImport("closeMobileInput", "qsock")]
    private static partial void CloseMobileInput(int target);
}
