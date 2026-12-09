using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;
using Q.Sock.UI.Views;
using Avalonia.Automation;
using Avalonia.VisualTree;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class DeviceSessionTests
{
    [Test]
    [AvaloniaTest]
    public void RevokingSessionRequiresTwoStepConfirmation()
    {
        var revoked = 0;
        var row = MessengerView.DeviceSessionRow("Android · Test", "localhost:5211", "02.12.2026 10:25",
            "PhoneAndroid", () =>
            {
                revoked++;
                return Task.CompletedTask;
            });
        UiTestExtensions.WithWindow(
            row,
            _ =>
            {
                var confirm = UiTestExtensions.Button(row, "Завершить");
                Assert.That(!confirm.IsEffectivelyVisible, "Опасная команда требует подтверждения.");

                UiTestExtensions.Button(row, "Завершить сессию").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.That(revoked == 0 && confirm.IsEffectivelyVisible,
                    "Первое нажатие только показывает подтверждение.");

                UiTestExtensions.Button(row, "Отмена").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.That(!confirm.IsEffectivelyVisible && revoked == 0, "Отмена закрывает подтверждение.");

                UiTestExtensions.Button(row, "Завершить сессию").RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                confirm.RaiseEvent(new(Avalonia.Controls.Button.ClickEvent));
                Assert.That(revoked, Is.EqualTo(1),
                    "Подтверждение завершает выбранный сеанс один раз.");
            }
        );
    }
}
