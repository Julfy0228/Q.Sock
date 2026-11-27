using Avalonia;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Q.Sock.Core;

namespace Q.Sock.UI;

public sealed partial class MessengerStyles : Styles
{
    public MessengerStyles() => AvaloniaXamlLoader.Load(this);

    public static bool IsPreviousDefault(MessengerTheme theme)
    {
        var previous = new Dictionary<string, string>
        {
            ["background"] = "#171A22",
            ["panel"] = "#202430",
            ["surface"] = "#2B3040",
            ["text"] = "#ECEEF5",
            ["muted"] = "#A2A8BD",
            ["accent"] = "#8585FF",
        };
        return theme.Name == "Сумерки"
            && previous.All(pair => theme.Colors.GetValueOrDefault(pair.Key) == pair.Value);
    }

    public static void ApplyPalette(StyledElement target, MessengerTheme theme)
    {
        foreach (var (key, value) in theme.Colors)
            target.Resources[key] = Brush.Parse(value);
        var background = Color.Parse(theme.Colors["background"]);
        var text = Color.Parse(theme.Colors["text"]);
        var surface = Color.Parse(theme.Colors["surface"]);
        var panel = Color.Parse(theme.Colors["panel"]);
        var accent = Color.Parse(theme.Colors["accent"]);
        var roles = new Dictionary<string, Color>
        {
            ["chrome"] = Blend(background, Colors.Black, .29),
            ["popup"] = Blend(background, Colors.Black, .4),
            ["selection"] = Blend(surface, Colors.White, .04),
            ["separator"] = Blend(surface, Colors.White, .035),
            ["secondary"] = Blend(text, background, .32),
            ["message"] = Blend(text, background, .12),
            ["accentHover"] = Blend(Color.Parse(theme.Colors["accent"]), Colors.Black, .2),
            ["accentText"] = ReadableAccent(accent, text, background),
            ["accentPanelText"] = ReadableAccent(accent, text, panel),
            ["link"] = Blend(Color.Parse(theme.Colors["accent"]), text, .28),
            ["linkHover"] = Blend(Color.Parse(theme.Colors["accent"]), text, .48),
            ["danger"] = Color.Parse("#D9534F"),
            ["dangerHover"] = Color.Parse("#BF4140"),
            ["dangerText"] = Color.Parse("#F8817C"),
        };
        if (theme.Colors["background"] == "#313338" && theme.Colors["surface"] == "#383A40")
        {
            roles["chrome"] = Color.Parse("#232428");
            roles["popup"] = Color.Parse("#1E1F22");
            roles["selection"] = Color.Parse("#404249");
            roles["separator"] = Color.Parse("#3F4147");
            roles["secondary"] = Color.Parse("#B5BAC1");
            roles["message"] = Color.Parse("#DBDEE1");
        }
        foreach (var (key, value) in roles)
            target.Resources[key] = new SolidColorBrush(value);
        var calendarColors = new Dictionary<string, string>
        {
            ["CalendarViewBackground"] = "panel",
            ["CalendarViewForeground"] = "text",
            ["CalendarViewBorderBrush"] = "separator",
            ["CalendarViewNavigationButtonBackground"] = "surface",
            ["CalendarViewNavigationButtonBorderBrush"] = "separator",
            ["CalendarViewNavigationButtonBorderBrushPointerOver"] = "accent",
            ["CalendarViewNavigationButtonForegroundPointerOver"] = "text",
            ["CalendarViewNavigationButtonForegroundPressed"] = "text",
            ["CalendarViewCalendarItemForeground"] = "text",
            ["CalendarViewCalendarItemRevealBackground"] = "panel",
            ["CalendarViewCalendarItemRevealBorderBrush"] = "panel",
            ["CalendarViewOutOfScopeBackground"] = "panel",
            ["CalendarViewOutOfScopeForeground"] = "muted",
            ["CalendarViewBlackoutForeground"] = "muted",
            ["CalendarViewWeekDayForegroundDisabled"] = "muted",
            ["CalendarViewHoverBorderBrush"] = "accent",
            ["CalendarViewPressedBorderBrush"] = "accentHover",
            ["CalendarViewSelectedBorderBrush"] = "accent",
            ["CalendarViewSelectedHoverBorderBrush"] = "accent",
            ["CalendarViewSelectedPressedBorderBrush"] = "accentHover",
            ["CalendarDatePickerCalendarGlyphForeground"] = "secondary",
            ["CalendarDatePickerBackgroundPointerOver"] = "surface",
            ["CalendarDatePickerBorderBrushPointerOver"] = "accent",
        };
        foreach (var (key, color) in calendarColors)
            target.Resources[key] = target.Resources[color];
        foreach (
            var (legacy, modern) in new[]
            {
                ("AccentBrush", "accent"),
                ("AccentHoverBrush", "accentHover"),
                ("InputBackgroundBrush", "background"),
                ("ButtonBackgroundBrush", "surface"),
                ("ButtonHoverBrush", "selection"),
                ("PrimaryTextBrush", "text"),
                ("SelectionBrush", "selection"),
                ("DangerBrush", "danger"),
            }
        )
            target.Resources[legacy] = target.Resources[modern];
        foreach (
            var name in new[]
            {
                "TextControlBackground",
                "TextControlBackgroundPointerOver",
                "TextControlBackgroundFocused",
            }
        )
            target.Resources[name] = target.Resources["background"];
        target.Resources["TextControlBorderBrush"] = target.Resources["separator"];
        target.Resources["TextControlBorderBrushFocused"] = target.Resources["accent"];
        target.Resources["TextControlBorderBrushPointerOver"] = target.Resources["separator"];
        target.Resources["TextControlPlaceholderForeground"] = target.Resources["muted"];
        target.Resources["StringTextFlyoutCutText"] = "Вырезать";
        target.Resources["StringTextFlyoutCopyText"] = "Копировать";
        target.Resources["StringTextFlyoutPasteText"] = "Вставить";
        target.Resources["StringTextFlyoutSelectAllText"] = "Выделить всё";
        target.Resources["SystemAccentColor"] = Color.Parse(theme.Colors["accent"]);
    }

    private static Color ReadableAccent(Color accent, Color text, Color background)
    {
        if (Contrast(text, background) < 4.5)
            text = Contrast(Colors.White, background) >= Contrast(Colors.Black, background) ? Colors.White : Colors.Black;
        for (var step = 0; step <= 10; step++)
        {
            var candidate = Blend(accent, text, step / 10d);
            if (Contrast(candidate, background) >= 4.5)
                return candidate;
        }
        return text;
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(byte value)
        {
            var channel = value / 255d;
            return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
        }
        static double Luminance(Color color) => .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        var light = Luminance(first);
        var dark = Luminance(second);
        return (Math.Max(light, dark) + .05) / (Math.Min(light, dark) + .05);
    }

    private static Color Blend(Color first, Color second, double amount) =>
        Color.FromRgb(
            (byte)Math.Round(first.R * (1 - amount) + second.R * amount),
            (byte)Math.Round(first.G * (1 - amount) + second.G * amount),
            (byte)Math.Round(first.B * (1 - amount) + second.B * amount)
        );
}
