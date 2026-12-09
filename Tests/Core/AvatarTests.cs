using NUnit.Framework;
using Q.Sock.Core;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class AvatarTests
{
    [Test]
    public void PaletteContains32DistinctColors()
    {
        Assert.That(AvatarColors.Palette, Has.Count.EqualTo(32), "Палитра должна содержать 32 цвета.");
        Assert.That(AvatarColors.Palette.Distinct().Count(), Is.EqualTo(32),
            "Цвета палитры должны быть разными.");
    }

    [Test]
    public void ColorIsStablePerIdAndDistinctPerEntityKind()
    {
        for (var index = 0; index < 256; index++)
        {
            var id = Guid.Parse($"00000000-0000-0000-0000-{index:x12}");
            var userColor = AvatarColors.For(id, AvatarKind.User);
            Assert.That(userColor, Is.EqualTo(AvatarColors.For(id, AvatarKind.User)),
                "Цвет должен сохраняться для ID.");
            Assert.That(userColor, Is.Not.EqualTo(AvatarColors.For(id, AvatarKind.Chat)),
                "Типы сущностей должны иметь разные цвета для одного ID.");
            Assert.That(userColor, Is.Not.EqualTo(AvatarColors.For(id, AvatarKind.Space)),
                "Пространство должно иметь отдельное смещение.");
        }
    }

    [Test]
    public void SequentialIdsCoverTheWholePalette()
    {
        var usedColors = new HashSet<string>();
        for (var index = 0; index < 256; index++)
        {
            var id = Guid.Parse($"00000000-0000-0000-0000-{index:x12}");
            usedColors.Add(AvatarColors.For(id, AvatarKind.User));
        }
        Assert.That(usedColors, Has.Count.EqualTo(32),
            "Последовательные ID должны распределяться по всей палитре.");
    }

    [Test]
    public void PaletteKeepsInitialsReadable()
    {
        foreach (var hex in AvatarColors.Palette)
        {
            var channels = new[] { 1, 3, 5 }
                .Select(offset => Convert.ToInt32(hex.Substring(offset, 2), 16) / 255d)
                .Select(channel =>
                    channel <= 0.04045 ? channel / 12.92 : Math.Pow((channel + 0.055) / 1.055, 2.4)
                )
                .ToArray();
            var luminance = 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
            Assert.That(
                1.05 / (luminance + 0.05),
                Is.GreaterThanOrEqualTo(4.5),
                $"Буквы на цвете {hex} должны оставаться читаемыми."
            );
        }
    }
}
