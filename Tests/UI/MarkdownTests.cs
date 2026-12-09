using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;
using Q.Sock.UI.Views;
using Avalonia.Automation;
using Avalonia.Threading;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class MarkdownTests
{
    [Test]
    [AvaloniaTest]
    public void LessonLinkActionPassesLessonId()
    {
        var lesson = Guid.NewGuid();
        Guid? openedLesson = null;
        var lessonMessage = new MarkdownView($"[Открыть занятие](qsock-lesson:{lesson:D})", id =>
        {
            openedLesson = id;
            return Task.CompletedTask;
        });
        var lessonAction = ((SelectableTextBlock)lessonMessage.Children.Single()).Inlines!
            .OfType<InlineUIContainer>().Single().Child as Button;

        Assert.That(lessonAction, Is.Not.Null, "Напоминание должно содержать действие перехода.");
        lessonAction!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.That(openedLesson, Is.EqualTo(lesson), "Действие напоминания должно передать ID занятия.");
    }

    [Test]
    [AvaloniaTest]
    public void MaterialIconsAndEmojisStayPlainTextInMessages()
    {
        var originalMessage = ":ChatBubble: :smile: :material/Call: `:Call:`";
        var markdown = new MarkdownView(originalMessage);
        var paragraph = (SelectableTextBlock)markdown.Children.Single();
        var inlines = paragraph.Inlines!.ToArray();

        Assert.That(inlines.OfType<InlineUIContainer>(), Is.Empty,
            "Материальные иконки и смайлики не должны подставляться в сообщения.");
        Assert.That(
            string.Concat(inlines.OfType<Run>().Select(run => run.Text)),
            Is.EqualTo(originalMessage.Replace("`", "")),
            "Текстовые обозначения должны сохраняться обычным текстом."
        );
    }

    [Test]
    [AvaloniaTest]
    public void CodePreviewPreservesSourceLines()
    {
        const string example = "print(\"\x60\x60\x60\")\n\x60\x60\x60\nprint(42)\n";
        var view = MarkdownView.CodeBlock(example, "python");
        var text = view.GetVisualDescendants().OfType<SelectableTextBlock>().Single();

        Assert.That(
            string.Concat(text.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(run => run.Text)),
            Is.EqualTo(example),
            "Предпросмотр должен сохранять строки исходника, включая разделители Markdown."
        );
    }

    [Test]
    [AvaloniaTest]
    public void CopyButtonSitsNextToLanguageLabel()
    {
        var view = MarkdownView.CodeBlock("print(42)", "python");
        var copy = view.GetVisualDescendants().OfType<Button>().Single();
        Assert.That(Grid.GetColumn(copy) == 1 && AutomationProperties.GetName(copy) == "Копировать код",
            "Кнопка копирования должна находиться справа от языка блока.");
    }
}
