using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Plugins.Moodle;
using Q.Sock.UI;
using Q.Sock.UI.Plugins;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;

namespace Q.Sock.Tests.UI;

/// <summary>
/// Экспорт PNG-снимков интерфейса иконок и экранов с проверкой вмещения полей ввода.
/// Каталог вывода задаётся переменной окружения QSOCK_UI_CAPTURE_DIR,
/// по умолчанию — Tests/artifacts/ui-captures относительно корня репозитория.
/// </summary>
[TestFixture]
[Category("UI")]
internal sealed class UiCaptureTests
{
    internal static string OutputDirectory { get; } =
        Environment.GetEnvironmentVariable("QSOCK_UI_CAPTURE_DIR")
        ?? Path.Combine(RepositoryRoot(), "Tests", "artifacts", "ui-captures");

    [Test]
    [AvaloniaTest]
    public void ExportMaterialIconGallery()
    {
        Directory.CreateDirectory(OutputDirectory);
        var gallery = new WrapPanel
        {
            Width = 576,
            ItemWidth = 144,
            ItemHeight = 140,
        };
        foreach (
            var name in new[]
            {
                "Chat",
                "ChatOutlined",
                "ChatRounded",
                "ChatSharp",
                "ChatTwoTone",
                "AccountCircleTwoTone",
                "MedicationLiquidTwoTone",
                "PlayCircleFilledWhite",
            }
        )
        {
            gallery.Children.Add(
                new StackPanel
                {
                    Margin = new Thickness(10),
                    Children =
                    {
                        new MaterialIcon(name, 72) { Foreground = Brushes.DodgerBlue },
                        new TextBlock
                        {
                            Text = name,
                            FontSize = 11,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = Brushes.Black,
                        },
                    },
                }
            );
        }
        var surface = new Border { Background = Brushes.White, Child = gallery };
        surface.Measure(new Size(576, 280));
        surface.Arrange(new Rect(0, 0, 576, 280));
        using var bitmap = new RenderTargetBitmap(new PixelSize(576, 280), new Vector(96, 96));
        bitmap.Render(surface);
        var path = Path.Combine(OutputDirectory, "material-icons.png");
        bitmap.Save(path, new PngBitmapEncoderOptions());
        Assert.That(File.Exists(path), Is.True, "Галерея иконок должна быть выгружена в PNG.");
    }

    [Test]
    [AvaloniaTest]
    public void ExportScreensAndVerifyInputsFitWidth()
    {
        Directory.CreateDirectory(OutputDirectory);

        Capture(
            new LoginView { DataContext = new LoginViewModel { ServerUrl = "http://127.0.0.1:5210" } },
            320,
            640,
            "login-compact"
        );
        Capture(
            new LoginView { DataContext = new LoginViewModel { ServerUrl = "http://127.0.0.1:5210" } },
            390,
            844,
            "login-narrow"
        );
        Capture(
            new LoginView { DataContext = new LoginViewModel { ServerUrl = "http://127.0.0.1:5210" } },
            1000,
            844,
            "login-wide"
        );
        var context = new ClientPluginContext
        {
            Client = new MessengerClient("http://localhost", new CourseFixture()),
            RefreshWorkspace = () => { },
            ShowMessage = _ => { },
        };
        context.Client.Restore(
            new Q.Sock.Shared.Models.Auth.AuthResponse
            {
                AccessToken = "fixture-token",
                SessionId = Guid.NewGuid(),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            }
        );
        Capture(new LessonPlanningView(context), 390, 844, "lesson-narrow");
        Capture(new LessonPlanningView(context), 1000, 844, "lesson-wide");
        Capture(new SettingsView { DataContext = new SettingsViewModel() }, 390, 1000, "settings-narrow");
        Capture(new SettingsView { DataContext = new SettingsViewModel() }, 600, 1000, "settings-wide");
        Capture(
            new AppearanceView
            {
                DataContext = new AppearanceViewModel(
                    new MessengerTheme(),
                    _ => Task.CompletedTask,
                    () => Task.CompletedTask
                ),
            },
            390,
            1000,
            "appearance-narrow"
        );
        var workspace = new WorkspaceView();
        workspace.SetLayout(1280, false, false);
        Capture(workspace, 1280, 820, "workspace-wide");
        workspace = new WorkspaceView();
        workspace.SetLayout(390, false, false);
        Capture(workspace, 390, 844, "workspace-narrow");

        var palette = new WrapPanel
        {
            Margin = new Thickness(24),
            ItemSpacing = 20,
            LineSpacing = 20,
        };
        for (var index = 0; index < AvatarColors.Palette.Count; index++)
        {
            var sample = UiFactory.Avatar("М", 56);
            sample.Background = Brush.Parse(AvatarColors.Palette[index]);
            palette.Children.Add(sample);
        }
        Capture(palette, 640, 340, "avatar-palette");

        var sampleId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var stableAvatar = UiFactory.Avatar("Алексей", sampleId, AvatarKind.User);
        Assert.That(
            ((SolidColorBrush)stableAvatar.Background!).Color
                == Color.Parse(AvatarColors.For(sampleId, AvatarKind.User)),
            "UI должен использовать цвет ID без перекрытия цветом темы."
        );

        context.Client.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    private static void Capture(Control view, int width, int height, string name)
    {
        var host = new Border
        {
            Background = Brush.Parse("#313338"),
            Padding = name.StartsWith("lesson") ? new Thickness(24) : default,
        };
        if (name.StartsWith("lesson") || name.StartsWith("settings") || name.StartsWith("appearance"))
        {
            host.Styles.Add(new MessengerStyles());
            MessengerStyles.ApplyPalette(host, new MessengerTheme());
            host.Child = new ScrollViewer
            {
                Content = view,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            };
        }
        else
        {
            if (name.StartsWith("workspace") || name.StartsWith("login"))
            {
                host.Styles.Add(new MessengerStyles());
                MessengerStyles.ApplyPalette(host, new MessengerTheme());
            }
            host.Child = view;
        }
        var window = new Window
        {
            Content = host,
            Width = width,
            Height = height,
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        foreach (var input in view.GetVisualDescendants().OfType<TextBox>())
        {
            var position = input.TranslatePoint(default, window);
            if (input.IsVisible && position is { } point)
                Assert.That(
                    point.X >= -1 && point.X + input.Bounds.Width <= width + 1,
                    $"{name}: поле вышло за ширину окна."
                );
        }
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        bitmap.Render(host);
        bitmap.Save(Path.Combine(OutputDirectory, name + ".png"), new PngBitmapEncoderOptions());
        window.Close();
        Dispatcher.UIThread.RunJobs();
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Q.Sock.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? ".";
    }
}
