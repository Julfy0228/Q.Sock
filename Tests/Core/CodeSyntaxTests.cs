using NUnit.Framework;
using Q.Sock.Core;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Unit")]
internal sealed class CodeSyntaxTests
{
    [Test]
    public void LanguageIsDetectedFromExtensionIgnoringCase()
    {
        Assert.That(CodeSyntax.LanguageForFile("query.SQL"), Is.EqualTo("sql"),
            "Формат вложения должен определяться по расширению без учёта регистра.");
        Assert.That(CodeSyntax.LanguageForFile("header.hpp"), Is.EqualTo("cpp"),
            "Формат вложения должен определяться по расширению без учёта регистра.");
        Assert.That(CodeSyntax.LanguageForFile("report.pdf"), Is.Null,
            "Неизвестные расширения не должны определяться как код.");
    }

    [Test]
    public void PythonTokenizerKeepsFloorDivisionAndComment()
    {
        var python = CodeSyntax.Tokenize("return value // 2 # пояснение\nflag = True", "python").ToArray();

        Assert.That(
            python.Single(token => token.Kind == "comment").Text,
            Is.EqualTo("# пояснение"),
            "Целочисленное деление в Python не должно скрывать остаток строки."
        );
        Assert.That(
            python.Any(token => token.Kind == "number" && token.Text == "2"),
            "Целочисленное деление в Python не должно скрывать остаток строки."
        );
        Assert.That(
            python.Any(token => token.Kind == "keyword" && token.Text == "True"),
            "Целочисленное деление в Python не должно скрывать остаток строки."
        );
    }

    [Test]
    public void SqlKeywordsAreRecognizedCaseInsensitively()
    {
        Assert.That(
            CodeSyntax.Tokenize("SELECT name -- пояснение", "sql").First().Kind,
            Is.EqualTo("keyword"),
            "Ключевые слова SQL распознаются без учёта регистра."
        );
    }

    [Test]
    public void CSharpHighlightingPreservesSourceCode()
    {
        var code = "public string Value = \"// not a comment\";\n// настоящий комментарий\nvar number = 42;";
        var tokens = CodeSyntax.Tokenize(code, "csharp").ToArray();

        Assert.That(
            string.Concat(tokens.Select(token => token.Text)),
            Is.EqualTo(code),
            "Подсветка не должна менять исходный код."
        );
    }

    [Test]
    public void CommentMarkerInsideStringStaysString()
    {
        var code = "public string Value = \"// not a comment\";\n// настоящий комментарий\nvar number = 42;";
        var tokens = CodeSyntax.Tokenize(code, "csharp").ToArray();

        Assert.That(
            tokens.Any(token => token.Kind == "string" && token.Text.Contains("not a comment")),
            "Маркер комментария внутри строки должен остаться строкой."
        );
    }

    [Test]
    public void CommentsAreRecognizedSeparately()
    {
        var code = "public string Value = \"// not a comment\";\n// настоящий комментарий\nvar number = 42;";
        var tokens = CodeSyntax.Tokenize(code, "csharp").ToArray();

        Assert.That(
            tokens.Any(token => token.Kind == "comment" && token.Text.Contains("настоящий")),
            "Комментарий должен распознаваться отдельно."
        );
    }
}
