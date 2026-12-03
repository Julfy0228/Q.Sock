using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Views;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private bool searchingMessages;
    private bool searchResultsVisible => workspaceView.Panels.SearchResultsVisible;
    private int searchRevision;
    private int historyOffset;
    private Action? updateSearchLayout;

    private void ResetMessageSearch()
    {
        searchRevision++;
        searchingMessages = false;
        updateSearchLayout = null;
        closeMessageSearch = null;
        messageSearch = "";
        workspaceView.SearchResults.Children.Clear();
    }

    private void AddConversationSearch(ChatInfo chat, Grid toolbar, StackPanel actions)
    {
        var title = conversationHeaderTitle!;
        var pane = workspaceView.SearchResults;
        var field = Input("Поиск по переписке");
        field.IsVisible = false;
        Avalonia.Automation.AutomationProperties.SetName(field, "Поиск по переписке");
        Grid.SetColumn(field, 1);
        toolbar.Children.Add(field);

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        Vector savedScroll = default;
        var savedPages = 1;
        var savedOffset = 0;
        var wide = Bounds.Width >= WorkspaceView.WideLayoutWidth;

        var searchActions = Row();
        searchActions.IsVisible = false;
        Grid.SetColumn(searchActions, 2);
        toolbar.Children.Add(searchActions);
        var toggleResults = IconButton("ArrowForward", "Панель результатов поиска", () => Run(async () =>
        {
            workspaceView.Panels = workspaceView.Panels with { SearchResultsVisible = !searchResultsVisible };
            UpdateLayoutMode();
            await SavePanelPreferences();
        }), compact: true);
        searchActions.Children.Add(toggleResults);
        var open = IconButton("Search", "Поиск сообщений", () =>
        {
            savedScroll = messageScroll.Offset;
            savedPages = historyPages;
            savedOffset = historyOffset;
            wide = Bounds.Width >= WorkspaceView.WideLayoutWidth;
            searchingMessages = true;
            title.IsVisible = actions.IsVisible = false;
            field.IsVisible = searchActions.IsVisible = true;
            pane.Children.Clear();
            pane.Children.Add(Text("Введите слова для поиска", 14, "muted"));
            UpdateLayoutMode();
            field.Focus();
            return Task.CompletedTask;
        }, compact: true);
        actions.Children.Add(open);
        closeMessageSearch = CloseSearch;
        searchActions.Children.Add(IconButton("Close", "Закрыть поиск", () => Run(CloseSearch), compact: true));

        updateSearchLayout = () =>
        {
            var nextWide = Bounds.Width >= WorkspaceView.WideLayoutWidth;
            toggleResults.IsVisible = nextWide;
            toggleResults.Content = new MaterialIcon(searchResultsVisible ? "ArrowForward" : "ArrowBack", 20);
            var label = searchResultsVisible ? "Скрыть результаты поиска" : "Показать результаты поиска";
            ToolTip.SetTip(toggleResults, label);
            Avalonia.Automation.AutomationProperties.SetName(toggleResults, label);
            if (nextWide == wide)
                return;
            wide = nextWide;
            if (searchingMessages)
                RefreshSoon();
        };

        field.TextChanged += (_, _) =>
        {
            if (field.IsVisible)
                RefreshSoon();
        };
        field.DetachedFromVisualTree += (_, _) => timer.Stop();
        field.LostFocus += (_, _) =>
        {
            if (field.IsVisible && string.IsNullOrWhiteSpace(field.Text))
                _ = Run(CloseSearch);
        };
        timer.Tick += async (_, _) =>
        {
            timer.Stop();
            await Run(RefreshSearch);
        };
        field.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            Back();
        };

        void RefreshSoon()
        {
            searchRevision++;
            historyRequest++;
            timer.Stop();
            timer.Start();
        }

        async Task RefreshSearch()
        {
            if (client is not { } source || selectedChat?.Id != chat.Id || !field.IsVisible)
                return;
            var query = field.Text?.Trim() ?? "";
            var revision = searchRevision;
            if (!wide)
            {
                messageSearch = query;
                historyPages = query.Length == 0 ? savedPages : 1;
                await LoadMessages(restoreOffset: query.Length == 0 ? savedScroll : null);
                return;
            }
            if (messageSearch.Length > 0)
            {
                messageSearch = "";
                historyPages = savedPages;
                historyOffset = savedOffset;
                await LoadMessages(restoreOffset: savedScroll);
            }
            if (revision != searchRevision)
                return;
            await RenderResults(0);

            async Task RenderResults(int offset)
            {
                var results = query.Length == 0 ? [] : await source.Get<ChatMessage[]>(
                    $"api/chats/{chat.Id}/messages?offset={offset}&search={Uri.EscapeDataString(query)}");
                if (revision != searchRevision || source != client || selectedChat?.Id != chat.Id || !wide)
                    return;
                if (offset == 0)
                {
                    pane.Children.Clear();
                    pane.Children.Add(Text("Результаты поиска", 16, strong: true));
                }
                else if (pane.Children.LastOrDefault() is Button { Tag: "older-results" } more)
                    pane.Children.Remove(more);

                if (results.Length == 0)
                    pane.Children.Add(Text(query.Length == 0 ? "Введите слова для поиска"
                        : offset == 0 ? "Сообщения не найдены" : "Более ранних совпадений нет", 14, "muted"));
                foreach (var result in results.Reverse())
                {
                    var snippet = Text("", 14);
                    var match = result.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase);
                    if (match >= 0)
                    {
                        var start = Math.Max(0, match - 40);
                        var end = Math.Min(result.Text.Length, match + query.Length + 100);
                        snippet.Inlines!.Add(new Run((start > 0 ? "…" : "") + result.Text[start..match]));
                        snippet.Inlines.Add(new Run(result.Text.Substring(match, query.Length)) { FontWeight = FontWeight.Bold });
                        snippet.Inlines.Add(new Run(result.Text[(match + query.Length)..end] +
                            (end < result.Text.Length ? "…" : "")));
                    }
                    else
                        snippet.Text = result.Text;
                    var item = Button("Перейти к сообщению", () => Run(() => JumpToResult(result)));
                    item.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                    item.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                    item.Content = Column(
                        PersonIdentity(result.SenderName, result.SenderId, result.AvatarVersion,
                            color: result.SenderRoleColor),
                        snippet);
                    pane.Children.Add(item);
                }

                if (results.Length == 100)
                {
                    var next = Button("Более ранние совпадения", () => Task.CompletedTask);
                    next.Tag = "older-results";
                    next.Click += async (_, _) =>
                    {
                        next.IsEnabled = false;
                        try { await Run(() => RenderResults(offset + 100)); }
                        finally { next.IsEnabled = true; }
                    };
                    pane.Children.Add(next);
                }
            }

            async Task JumpToResult(ChatMessage result)
            {
                var offset = await source.Get<int>($"api/chats/{chat.Id}/messages/{result.Id}/offset");
                if (source != client || selectedChat?.Id != chat.Id || revision != searchRevision)
                    return;
                historyOffset = offset / 100 * 100;
                historyPages = 1;
                await LoadMessages();
                Dispatcher.UIThread.Post(() =>
                {
                    if (source == client && selectedChat?.Id == chat.Id)
                        messageList.Children.OfType<Control>()
                            .FirstOrDefault(row => row.Tag is ChatMessage message && message.Id == result.Id)
                            ?.BringIntoView();
                }, DispatcherPriority.Loaded);
            }
        }

        async Task CloseSearch()
        {
            timer.Stop();
            searchRevision++;
            var filtered = messageSearch.Length > 0;
            searchingMessages = false;
            field.IsVisible = searchActions.IsVisible = false;
            field.Text = "";
            title.IsVisible = actions.IsVisible = true;
            pane.Children.Clear();
            UpdateLayoutMode();
            open.Focus();
            if (filtered)
            {
                messageSearch = "";
                historyPages = savedPages;
                historyOffset = savedOffset;
                await LoadMessages(restoreOffset: savedScroll);
            }
        }
    }
}
