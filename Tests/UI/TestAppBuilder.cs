using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Styling;
using Avalonia.Automation;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Q.Sock.Core;
using Q.Sock.UI;

[assembly: AvaloniaTestApplication(typeof(Q.Sock.Tests.UI.TestAppBuilder))]

namespace Q.Sock.Tests.UI;

/// <summary>
/// Приложение для головных тестов UI: FluentTheme, тёмный вариант и настоящий
/// рендеринг через Skia (UseHeadlessDrawing = false), как в исходных проверках.
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder
            .Configure<TestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .UseSkia();
    }

    private sealed class TestApp : Application
    {
        public override void OnFrameworkInitializationCompleted()
        {
            Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            RequestedThemeVariant = ThemeVariant.Dark;
            base.OnFrameworkInitializationCompleted();
        }
    }
}

/// <summary>Общие помощники для UI-тестов.</summary>
internal static class UiTestExtensions
{
    internal static Button Button(Control view, string label) =>
        view.GetVisualDescendants()
            .OfType<Button>()
            .Single(button => Equals(button.Content, label) || AutomationProperties.GetName(button) == label);

    internal static void WithWindow(Control content, Action<Window> action)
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
}
