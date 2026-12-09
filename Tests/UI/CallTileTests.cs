using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.UI.Calls;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class CallTileTests
{
    [Test]
    [AvaloniaTest]
    public async Task CallTilesShowAvatarCameraPrioritySwapExpansionAndCameraOff()
    {
        var client = new MessengerClient("https://example.test");
        try
        {
            var tiles = new CallTiles();
            tiles.Add("peer", "Тест", "Тест", Guid.NewGuid(), null, client);
            var window = new Window { Content = tiles, Width = 400, Height = 720 };
            window.Show();
            window.UpdateLayout();
            Assert.That(tiles.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == "Т"),
                "Карточка без видео должна показывать аватар.");

            var camera = new byte[] { 1, 0, 1, 0, 255, 0, 0, 255 };
            var screen = new byte[] { 2, 0, 1, 0, 0, 0, 255, 255, 0, 0, 255, 255 };
            tiles.Update("peer", camera, null);
            var swap = tiles.GetVisualDescendants().OfType<Button>().Single(x => x.Width == 96);
            var expand = tiles.GetVisualDescendants().OfType<Button>()
                .Single(x => Avalonia.Automation.AutomationProperties.GetName(x) == "Развернуть");
            Image MainImage() => tiles.GetVisualDescendants().OfType<Image>()
                .Single(x => !x.IsHitTestVisible && x.IsEffectivelyVisible);
            int MainWidth() => ((Bitmap)MainImage().Source!).PixelSize.Width;

            Assert.That(!swap.IsVisible && MainImage().Stretch == Stretch.UniformToFill,
                "Одна камера должна заполнять карточку без миниатюры.");

            tiles.Update("peer", null, screen);
            Assert.That(swap.IsVisible && MainWidth() == 2, "Демонстрация должна получать приоритет.");
            swap.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Assert.That(MainWidth(), Is.EqualTo(1), "Нажатие на миниатюру должно менять источники местами.");

            expand.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            Assert.That(!swap.IsVisible && MainImage().Stretch == Stretch.Uniform,
                "Развёрнутая камера должна вписываться в карточку без миниатюры.");

            tiles.Update("peer", [], []);
            window.UpdateLayout();
            Assert.That(!expand.IsVisible && !tiles.GetVisualDescendants().OfType<Image>().Any(x => x.IsEffectivelyVisible),
                "Остановка удалённого видео должна сразу скрыть последний кадр.");
            tiles.Clear();
            window.Close();
        }
        finally
        {
            await client.DisposeAsync();
        }
    }
}
