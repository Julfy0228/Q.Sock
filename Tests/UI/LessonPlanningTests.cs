using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.Core;
using Q.Sock.Plugins.Moodle;
using Q.Sock.UI.Plugins;
using Q.Sock.UI;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class LessonPlanningTests
{
    [Test]
    [AvaloniaTest]
    public void LessonDateSuggestsNumeratorAndManualChoiceSticks()
    {
        var context = new ClientPluginContext
        {
            Client = new MessengerClient("http://localhost", new CourseFixture()),
            RefreshWorkspace = () => { },
            ShowMessage = _ => { },
        };
        context.Client.Restore(
            new Q.Sock.Shared.Models.Auth.AuthResponse
            {
                AccessToken = "fixture-token",
                SessionId = Guid.NewGuid(),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            }
        );
        var view = new LessonPlanningView(context);
        var host = new Border
        {
            Background = Avalonia.Media.Brush.Parse("#313338"),
            Padding = new Thickness(24),
            Child = new ScrollViewer
            {
                Content = view,
                HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            },
        };
        host.Styles.Add(new MessengerStyles());
        MessengerStyles.ApplyPalette(host, new MessengerTheme());
        var window = new Window { Content = host, Width = 390, Height = 844 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var pickers = view.GetVisualDescendants().OfType<CalendarDatePicker>().ToArray();
            var lessonDay = pickers.Single(picker =>
                (Avalonia.Automation.AutomationProperties.GetLabeledBy(picker) as TextBlock)?.Text == "Дата");
            var numerator = pickers.Single(picker =>
                (Avalonia.Automation.AutomationProperties.GetLabeledBy(picker) as TextBlock)?.Text == "Дата в первой неделе числителя");
            var september = Enumerable.Range(DateTime.Today.Year + 1, 10)
                .Select(year => new DateTime(year, 9, 1))
                .First(day => day.DayOfWeek == DayOfWeek.Sunday);

            lessonDay.SelectedDate = september.AddDays(2);
            Assert.That(numerator.SelectedDate, Is.EqualTo(september.AddDays(1)),
                $"Для {lessonDay.SelectedDate:dd.MM.yyyy} ожидалась опорная дата {september.AddDays(1):dd.MM.yyyy}, выбрано {numerator.SelectedDate:dd.MM.yyyy}.");
            numerator.SelectedDate = september.AddDays(8);
            lessonDay.SelectedDate = september.AddDays(9);
            Assert.That(numerator.SelectedDate, Is.EqualTo(september.AddDays(8)),
                "При выборе другой даты занятия ручная настройка числителя должна сохраниться.");
        }
        finally
        {
            window.Close();
            context.Client.DisposeAsync().AsTask().GetAwaiter().GetResult();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [Test]
    [AvaloniaTest]
    public void LessonActionsAreHiddenWithoutServerModule()
    {
        var context = new ClientPluginContext
        {
            Client = new MessengerClient("http://localhost", new CourseFixture()),
            RefreshWorkspace = () => { },
            ShowMessage = _ => { },
        };
        context.Client.Restore(
            new Q.Sock.Shared.Models.Auth.AuthResponse
            {
                AccessToken = "fixture-token",
                SessionId = Guid.NewGuid(),
                ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            }
        );

        Assert.That(new MoodleClientPlugin().GetActions(context), Has.Count.EqualTo(0),
            "Учебные действия не должны появляться без серверного модуля."
        );
        context.Client.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
