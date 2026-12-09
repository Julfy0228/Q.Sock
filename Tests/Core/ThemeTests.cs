using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.UI;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class ThemeTests
{
    [Test]
    public void QrExportAndReadPreserveTheTheme()
    {
        var theme = new MessengerTheme { Name = "Проверка QR" };
        using var image = new MemoryStream(theme.QrPng());
        var imported = MessengerTheme.Parse(QrCodeReader.Decode(image));

        Assert.That(imported.Name, Is.EqualTo(theme.Name), "Экспорт и чтение QR должны сохранять тему.");
        Assert.That(imported.Colors, Is.EqualTo(theme.Colors), "Экспорт и чтение QR должны сохранять тему.");
    }

    [Test]
    public void ParseRejectsThemeWithMissingPanelColor()
    {
        var incomplete = new MessengerTheme();
        incomplete.Colors.Remove("panel");
        Assert.That(
            () => MessengerTheme.Parse(incomplete.Export()),
            Throws.TypeOf<ArgumentException>().Or.TypeOf<System.IO.InvalidDataException>(),
            "Тема без обязательного цвета должна отклоняться."
        );
    }

    [Test]
    public void ParseRejectsThemeWithoutNameAndColors()
    {
        Assert.That(
            () => MessengerTheme.Parse("{\"version\":1,\"name\":null,\"colors\":null}"),
            Throws.TypeOf<ArgumentException>().Or.TypeOf<System.IO.InvalidDataException>(),
            "Тема без имени и цветов должна отклоняться."
        );
    }
}
