using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.UI;
using Q.Sock.UI.Views;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class KeyboardFocusTests
{
    [Test]
    [AvaloniaTest]
    public void CallControlAndMessageActionsAreKeyboardAccessibleInBothThemes()
    {
        var control = new Button { Content = "Микрофон", Width = 40, Height = 40 };
        control.Classes.Add("call-control");
        var edit = new Button { Content = "Редактировать" };
        var actions = new StackPanel { Children = { edit } };
        actions.Classes.Add("message-actions");
        var row = new Border { Child = actions };
        row.Classes.Add("message-row");

        UiTestExtensions.WithWindow(
            new StackPanel { Children = { control, row } },
            window =>
            {
                foreach (var dark in new[] { false, true })
                {
                    window.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
                    MessengerStyles.ApplyPalette((Border)window.Content!, MessengerTheme.Standard(dark));
                    Assert.That(control.Focus(NavigationMethod.Tab), Is.True,
                        "Кнопка звонка должна получать фокус с клавиатуры.");
                    Dispatcher.UIThread.RunJobs();
                    var presenter = control.GetVisualDescendants().OfType<ContentPresenter>().Single();
                    Assert.That(control.FocusAdorner is null && presenter.BorderThickness == new Thickness(2) &&
                          presenter.Bounds.Size == control.Bounds.Size,
                        "Рамка должна совпадать с границами одной кнопки звонка.");
                    Assert.That(actions.Opacity == 0, "Действия сообщения скрываются после ухода фокуса.");
                    Assert.That(edit.Focus(NavigationMethod.Tab), Is.True,
                        "Действия сообщения должны быть доступны с клавиатуры.");
                    Dispatcher.UIThread.RunJobs();
                    Assert.That(actions.Opacity == 1, "Действие сообщения должно появиться при получении фокуса.");
                }
            }
        );
    }
}
