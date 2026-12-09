using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;
using Q.Sock.UI.Views;
using Avalonia;
using Avalonia.Headless;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class ContextMenuTests
{
    [Test]
    [AvaloniaTest]
    public void MenuIconFollowsItemTextColor()
    {
        var item = new MenuItem { Header = "Удалить" };
        MessengerView.SetMenuIcon(item, "DeleteOutlineOutlined");
        var header = (StackPanel)item.Header!;
        var icon = header.Children.OfType<MaterialIcon>().Single();
        var label = header.Children.OfType<TextBlock>().Single();

        label.Foreground = Brushes.Red;
        Assert.That(Equals(icon.Foreground, Brushes.Red), "Значок должен брать цвет текста пункта меню.");
        label.Foreground = Brushes.Gray;
        Assert.That(Equals(icon.Foreground, Brushes.Gray), "Значок должен обновляться при смене цвета пункта.");
    }

    [Test]
    [AvaloniaTest]
    public void LongPressOpensMenuAndShortTapDoesNot()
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
        UiTestExtensions.WithWindow(
            row,
            window =>
            {
                var point = new Point(20, 10);
                window.MouseDown(point, MouseButton.Left);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.That(menu.IsOpen, Is.False, "Короткое касание не должно открывать меню.");

                window.MouseDown(point, MouseButton.Left);
                window.MouseMove(point + new Vector(30, 0), RawInputModifiers.LeftMouseButton);
                window.MouseUp(point + new Vector(30, 0), MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.That(menu.IsOpen, Is.False, "Прокрутка или выделение не должны открывать меню.");

                window.MouseDown(point, MouseButton.Left);
                Thread.Sleep(520);
                window.MouseUp(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.That(menu.IsOpen, Is.True,
                    "Удержание над текстом должно открыть меню после отпускания.");
                menu.Close();
            }
        );
    }
}
