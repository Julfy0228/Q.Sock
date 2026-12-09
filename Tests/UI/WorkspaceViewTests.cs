using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless.NUnit;
using NUnit.Framework;
using Q.Sock.UI;
using Q.Sock.UI.Views;
using Avalonia.Headless;

namespace Q.Sock.Tests.UI;

[TestFixture]
[Category("UI")]
internal sealed class WorkspaceViewTests
{
    [Test]
    [AvaloniaTest]
    public void WorkspaceLayoutAdaptsToWidthAndKeepsPanelSizes()
    {
        var view = new WorkspaceView();
        var sidebar = view.FindControl<Border>("SidebarPanel")!;
        var members = view.FindControl<Border>("MembersPanel")!;
        var conversationFrame = view.FindControl<Grid>("ConversationFrame")!;
        UiTestExtensions.WithWindow(
            view,
            window =>
            {
                void Arrange(double width, bool showingConversation, bool directChat, bool? membersOpen = null)
                {
                    window.Width = width;
                    view.SetLayout(width, showingConversation, directChat, membersOpen);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }

                Arrange(390, false, false);
                Assert.That(
                    sidebar.IsEffectivelyVisible && sidebar.Bounds.Width == view.Workspace.Bounds.Width,
                    "Список чатов должен занимать всю ширину узкого окна."
                );

                Arrange(390, true, false);
                Assert.That(
                    !sidebar.IsVisible
                        && view.Conversation.IsEffectivelyVisible
                        && conversationFrame.Bounds.Width == view.Workspace.Bounds.Width,
                    "В узком окне переписка должна заменять список."
                );

                Arrange(1280, true, false);
                Assert.That(
                    members.IsVisible
                        && sidebar.Bounds.Right == conversationFrame.Bounds.Left
                        && conversationFrame.Bounds.Right == members.Bounds.Left
                        && members.Bounds.Right == view.Workspace.Bounds.Width,
                    "В широком окне чат должен быть между каналами и участниками."
                );

                var left = view.FindControl<GridSplitter>("SidebarSplitter")!;
                var right = view.FindControl<GridSplitter>("DetailsSplitter")!;
                Assert.That(left.IsEffectivelyVisible && right.IsEffectivelyVisible,
                    "Границы обеих панелей должны быть доступны в широком окне.");

                var initialSidebar = sidebar.Bounds.Width;
                var initialMembers = members.Bounds.Width;
                Drag(left, 36);
                Drag(right, -30);
                Arrange(850, true, false);
                Assert.That(!left.IsVisible && !right.IsVisible, "В среднем окне разделители должны скрываться.");
                Arrange(1280, true, false);
                Assert.That(sidebar.Bounds.Width == initialSidebar + 36 && members.Bounds.Width == initialMembers + 30,
                    "Перетаскивание и сужение окна должны сохранять размеры панелей.");

                var callDock = view.FindControl<ContentControl>("CallDockHost")!;
                view.SetCallDock(new Border { Height = 50 });
                Arrange(1280, true, false);
                Assert.That(callDock.IsVisible && callDock.Bounds.Left == sidebar.Bounds.Left
                    && callDock.Bounds.Top == sidebar.Bounds.Bottom,
                    "Свёрнутый звонок должен занимать своё место под навигацией.");
                Drag(left, -sidebar.Bounds.Width);
                Arrange(1280, true, true);
                Assert.That(!sidebar.IsVisible && left.IsVisible && callDock.Bounds.Left == 0,
                    "Список личных чатов должен закрываться краем, а звонок оставаться в левой панели.");
                Drag(left, 235);
                Arrange(1280, true, true);
                Assert.That(sidebar.IsVisible && sidebar.Bounds.Width == 235,
                    "Закрытый список должен открываться тем же краем.");
                Arrange(390, true, true);
                Assert.That(callDock.Bounds.Top == conversationFrame.Bounds.Bottom
                    && callDock.Bounds.Width == view.Workspace.Bounds.Width,
                    "На телефоне панель звонка должна стоять под перепиской.");
                view.SetCallDock(null);
                Arrange(1280, true, false);

                view.Activity.IsVisible = true;
                view.SetLayout(1280, true, false, profilePage: true);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.That(sidebar.IsVisible && !view.Conversation.IsEffectivelyVisible && !members.IsVisible &&
                    view.Activity.Bounds.Left >= sidebar.Bounds.Right && view.Activity.Bounds.Width >= 400,
                    "Страница профиля должна открываться в рабочей области рядом с навигацией.");
                view.Activity.IsVisible = false;

                Arrange(1280, true, true);
                Assert.That(
                    !members.IsVisible && conversationFrame.Bounds.Right == view.Workspace.Bounds.Width,
                    "В личном чате не должно оставаться места под панель участников."
                );
                Arrange(760, false, false);
                Assert.That(
                    sidebar.IsEffectivelyVisible && !view.FindControl<Border>("BottomBar")!.IsVisible,
                    "Граница адаптивности изменилась."
                );
                Arrange(390, true, false, true);
                Assert.That(
                    members.IsEffectivelyVisible && !view.Conversation.IsEffectivelyVisible
                    && members.Bounds.Width == view.Workspace.Bounds.Width,
                    "На телефоне список участников должен заменять переписку."
                );
                Arrange(1280, true, false, false);
                Assert.That(
                    !members.IsVisible && conversationFrame.Bounds.Right == view.Workspace.Bounds.Width,
                    "Закрытая панель не должна занимать место."
                );

                void Drag(GridSplitter splitter, double delta)
                {
                    var start = splitter.TranslatePoint(new Point(3, 10), window)!.Value;
                    window.MouseDown(start, MouseButton.Left);
                    window.MouseMove(start + new Vector(delta, 0), RawInputModifiers.LeftMouseButton);
                    window.MouseUp(start + new Vector(delta, 0), MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
            }
        );
    }

    [Test]
    [AvaloniaTest]
    public void SidebarSectionsKeepStableHeadingAndCollapsedSearch()
    {
        var view = new WorkspaceView();
        var sidebar = view.FindControl<Border>("SidebarPanel")!;
        UiTestExtensions.WithWindow(
            view,
            window =>
            {
                view.SidebarTitle.IsVisible = true;
                var heading = view.FindControl<Grid>("SidebarHeading")!;
                var searchButton = view.FindControl<Button>("OpenSidebarSearch")!;
                Point? headingPosition = null;
                foreach (var section in new[] { "Чаты", "Пространства", "Звонки", "Профиль" })
                {
                    var hasSearch = section is "Чаты" or "Пространства";
                    view.SidebarTitle.Text = section;
                    view.SetActions(hasSearch ? new Button { Content = "+" } : null);
                    view.SetLayout(390, false, false, navigationCanSearch: hasSearch);
                    window.UpdateLayout();
                    var currentPosition = view.SidebarTitle.TranslatePoint(default, sidebar);
                    headingPosition ??= currentPosition;
                    Assert.That(currentPosition == headingPosition && currentPosition is not null,
                        $"Заголовок «{section}» сместился.");
                    Assert.That(searchButton.IsVisible == hasSearch && !view.SearchBackground.IsVisible,
                        $"Поиск в разделе «{section}» должен быть свёрнут.");
                }
                view.SetLayout(390, false, false, navigationCanSearch: true, navigationSearchOpen: true);
                Assert.That(!heading.IsVisible && view.SearchBackground.IsVisible && Grid.GetRow(view.SearchBackground) == 0,
                    "Раскрытый поиск должен заменять заголовок.");
                view.SetLayout(1280, false, false, navigationCanSearch: true);
                Assert.That(heading.IsVisible && searchButton.IsVisible && !view.SearchBackground.IsVisible,
                    "На широком экране поиск должен открываться по кнопке в заголовке.");
                view.SetLayout(1280, false, false, navigationCanSearch: true, navigationSearchOpen: true);
                Assert.That(!heading.IsVisible && view.SearchBackground.IsVisible && Grid.GetRow(view.SearchBackground) == 0,
                    "На широком экране раскрытый поиск тоже должен заменять заголовок.");
            }
        );
    }
}
