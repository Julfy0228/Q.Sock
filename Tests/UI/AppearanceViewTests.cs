using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.UI;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class AppearanceViewTests
{
    [Test]
    [AvaloniaTest]
    public void AppearanceEditorSavesTrimmedNameAndSelectedColor()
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
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                var title = view.GetVisualDescendants().OfType<TextBox>()
                    .Single(input => AutomationProperties.GetName(input) == "Название темы");
                var colors = view.GetVisualDescendants().OfType<ColorView>().ToArray();
                Assert.That(colors.Length == 6 && colors.All(color => !color.IsAlphaEnabled && !color.IsVisible),
                    "Для шести цветов нужны сворачиваемые палитры без прозрачности.");

                title.Text = "  Проверка привязки  ";
                var background = colors.Single(color => AutomationProperties.GetName(color) == "Фон");
                view.GetVisualDescendants().OfType<ToggleButton>()
                    .Single(toggle => AutomationProperties.GetName(toggle) == "Фон").IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.That(background.IsVisible && background.IsHexInputVisible,
                    "В выбранной палитре должны быть видны цвет и HEX.");
                background.Color = Color.Parse("#123456");
                Dispatcher.UIThread.RunJobs();

                UiTestExtensions.Button(view, "Сохранить копию").Command!.Execute(null);
                Assert.That(applied?.Name == "Проверка привязки" && applied.Colors["background"] == "#123456",
                    "Редактор отправил старые значения темы.");

                UiTestExtensions.Button(view, "Отмена").Command!.Execute(null);
                Assert.That(cancelled, "Команда отмены редактирования темы не подключена.");
            }
        );
    }
}
