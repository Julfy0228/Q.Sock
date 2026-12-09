using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class IconTests
{
    [Test]
    [AvaloniaTest]
    public void CatalogContainsAllMuiIconsAndEveryGeometryIsReadable()
    {
        Assert.That(MaterialIcon.Names, Has.Count.EqualTo(10750), "Каталог MUI обрезан.");
        foreach (var name in MaterialIcon.Names)
        {
            Assert.That(
                () => new MaterialIcon(name),
                Throws.Nothing,
                $"Не удалось прочитать геометрию {name}."
            );
        }
    }

    [Test]
    [AvaloniaTest]
    public void AppIconsMapsLegacyAndMaterialNames()
    {
        Assert.That(AppIcons.Create("plus") is MaterialIcon { IconName: "Add" },
            "Основным набором должен быть Material.");
        Assert.That(AppIcons.Create("message-circle") is MaterialIcon { IconName: "ChatBubble" },
            "Старые сообщения должны поддерживать прежние имена.");
        Assert.That(AppIcons.Create("chat_bubble_outlined") is MaterialIcon { IconName: "ChatBubbleOutlined" },
            "Имена в нижнем регистре с подчёркиванием не распознаны.");
        Assert.That(AppIcons.Create("material/Call") is MaterialIcon { IconName: "Call" },
            "Явное имя Material не распознано.");
        Assert.That(!AppIcons.Exists("material/ThisIconDoesNotExist"),
            "Неизвестное имя не должно приниматься.");
    }

    [Test]
    [AvaloniaTest]
    public void CircleFillIsNotStrokeAndOutlineHoleStaysTransparent()
    {
        var circle = Render("Circle");
        Assert.That(Alpha(circle, 48, 48), Is.EqualTo(255),
            "Заливка Material не должна превращаться в обводку.");
        var ring = Render("RadioButtonUnchecked");
        Assert.That(Alpha(ring, 48, 48), Is.EqualTo(0),
            "Отверстие контура должно оставаться прозрачным.");
    }

    [Test]
    [AvaloniaTest]
    public void TwoToneAlphaIsPreserved()
    {
        var twoTone = Render("AccountCircleTwoTone");
        Assert.That(Alpha(twoTone, 48, 20), Is.InRange(74, 79), "Прозрачность Two Tone потеряна.");
    }

    [Test]
    [AvaloniaTest]
    public void SvgTransformPreservesIconScale()
    {
        var transformed = Render("PlayCircleFilledWhite");
        Assert.That(Alpha(transformed, 48, 12) == 255 && Alpha(transformed, 48, 2) == 0,
            "SVG transform должен сохранять масштаб иконки.");
    }

    [Test]
    [AvaloniaTest]
    public void GroupAlphaAppliesAfterOverlay()
    {
        var grouped = Render("MedicationLiquidTwoTone");
        Assert.That(Alpha(grouped, 18, 34), Is.InRange(74, 79),
            "Прозрачность группы должна применяться после наложения её элементов.");
    }

    private static byte[] Render(string name)
    {
        var icon = new MaterialIcon(name, 96) { Foreground = Brushes.White };
        icon.Measure(new Size(96, 96));
        icon.Arrange(new Rect(0, 0, 96, 96));
        using var bitmap = new RenderTargetBitmap(new PixelSize(96, 96), new Vector(96, 96));
        bitmap.Render(icon);
        var pixels = new byte[96 * 96 * 4];
        var pointer = Marshal.AllocHGlobal(pixels.Length);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, 96, 96), pointer, pixels.Length, 96 * 4);
            Marshal.Copy(pointer, pixels, 0, pixels.Length);
            return pixels;
        }
        finally
        {
            Marshal.FreeHGlobal(pointer);
        }
    }

    private static byte Alpha(byte[] pixels, int x, int y) => pixels[(y * 96 + x) * 4 + 3];
}
