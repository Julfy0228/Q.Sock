using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;
using Avalonia.VisualTree;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class SettingsViewTests
{
    [Test]
    [AvaloniaTest]
    public void SettingsCommandsAreBoundAndRotationUpdatesModel()
    {
        var removed = 0;
        var rotationCount = 0;
        var model = new SettingsViewModel { ShowRotation = true, AllowRotation = true };
        model.RotationChanged += (_, _) => rotationCount++;
        var view = new SettingsView { DataContext = model };
        UiTestExtensions.WithWindow(
            view,
            _ =>
            {
                model.Accounts.Add(
                    new(
                        "Сохранённый аккаунт",
                        new(() => Task.CompletedTask),
                        new(() =>
                        {
                            removed++;
                            return Task.CompletedTask;
                        })
                    )
                );
                Dispatcher.UIThread.RunJobs();
                view.UpdateLayout();

                UiTestExtensions.Button(view, "Удалить сохранённый вход").Command!.Execute(null);
                Assert.That(removed, Is.EqualTo(1), "Динамическая команда аккаунта потеряна.");

                var rotation = view.GetVisualDescendants().OfType<ToggleSwitch>().Single();
                Assert.That(Equals(rotation.OnContent, "Вкл") && Equals(rotation.OffContent, "Выкл"),
                    "У переключателей должны быть русские подписи состояний.");
                rotation.IsChecked = false;
                Dispatcher.UIThread.RunJobs();
                Assert.That(!model.AllowRotation && rotationCount == 1,
                    "Переключатель поворота не обновляет модель.");
                Assert.That(
                    !view.GetVisualDescendants().OfType<Button>().Any(button => Equals(button.Content, "Оформление")),
                    "В общих настройках появилась дублирующая кнопка оформления."
                );
            }
        );
    }
}
