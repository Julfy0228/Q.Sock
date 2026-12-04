using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Q.Sock.Shared.Models;
using Q.Sock.UI.Views;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private StackPanel railItems => workspaceView.RailItems;
    private TextBlock sidebarTitle => workspaceView.SidebarTitle;
    private TextBox navigationSearch => workspaceView.Search;
    private StackPanel memberList => workspaceView.Members;
    private Grid bottomNavigation => workspaceView.BottomNavigation;
    private bool navigationSearchOpen;
    private bool NavigationCanSearch => navigationSection is "Чаты" or "Пространства";

    private void SetNavigationSearch(bool open)
    {
        navigationSearchOpen = open;
        if (!open)
            navigationSearch.Text = "";
        UpdateLayoutMode();
        if (open)
            navigationSearch.Focus();
    }
    private string navigationSection = "Чаты";
    private CallInfo[] availableCalls = [];
    private MemberInfo[] conversationMembers = [];
    private bool composingLayout;
    private bool compactWorkspace;
    private bool? membersOpen;
    private Vector navigationOffset;

    private void RestoreNavigationScroll() => Avalonia.Threading.Dispatcher.UIThread.Post(
        () => workspaceView.NavigationScroller.Offset = navigationOffset,
        Avalonia.Threading.DispatcherPriority.Loaded);

    private string DisplayName =>
        string.IsNullOrWhiteSpace(profile?.DisplayName)
            ? account?.UserName ?? "Пользователь"
            : profile.DisplayName;

    private async Task LoadPanelPreferences()
    {
        if (await preferences.Read("workspace-panels") is not { } json)
            return;
        try
        {
            workspaceView.Panels = JsonSerializer.Deserialize<Views.WorkspaceView.PanelPreferences>(json) ?? new();
        }
        catch (JsonException)
        {
            workspaceView.Panels = new();
        }
    }

    private Task SavePanelPreferences() =>
        preferences.Write("workspace-panels", JsonSerializer.Serialize(workspaceView.Panels));

    private async Task ToggleSidebar()
    {
        workspaceView.Panels = workspaceView.Panels with { SidebarVisible = !workspaceView.Panels.SidebarVisible };
        RebuildNavigation();
        UpdateLayoutMode();
        await SavePanelPreferences();
    }

    private void BuildWorkspace()
    {
        showingLogin = false;
        loginView = null;
        root.Children.Clear();
        workspace.IsVisible = true;
        status.Text = "";
        navigationSearch.TextChanged -= NavigationSearchChanged;
        navigationSearch.TextChanged += NavigationSearchChanged;
        navigationSearch.LostFocus -= NavigationSearchLostFocus;
        navigationSearch.LostFocus += NavigationSearchLostFocus;
        root.Children.Add(workspaceView);
        ShowEmptyConversation("Выберите чат", "");
        RebuildNavigation();
        UpdateLayoutMode();
    }

    private void NavigationSearchChanged(object? sender, TextChangedEventArgs args) =>
        RebuildNavigation();

    private void NavigationSearchLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (navigationSearchOpen && string.IsNullOrWhiteSpace(navigationSearch.Text))
            SetNavigationSearch(false);
    }

    private void UpdateLayoutMode()
    {
        if (composingLayout)
            return;
        composingLayout = true;
        try
        {
            UpdateCallLayout();
            var viewport = ContentViewport;
            loginView?.SetViewport(viewport);
            if (documentation is not null)
                documentation.Height = Math.Max(100, viewport.Height - 210);
            updateDialogLayout?.Invoke();
            var narrow = Bounds.Width < 760;
            if (compactWorkspace != narrow)
            {
                compactWorkspace = narrow;
                if (!narrow && navigationSection == "Пространства" && selectedGuild is null)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => NavigateTo("Чаты"));
                }
                else
                    RebuildNavigation();
            }
            if (spaceBack is not null)
                spaceBack.IsVisible = narrow;
            if (sidebarToggle is not null)
                sidebarToggle.IsVisible = Bounds.Width >= WorkspaceView.WideLayoutWidth && navigationSection != "Профиль" && selectedGuild is null;
            UpdateInlineCallPresentation();
            var beforeCompact = workspaceView.IsSidebarCompact;
            workspaceView.SetLayout(
                Bounds.Width, showConversation, selectedChat?.Type == "direct", membersOpen,
                profilePage: navigationSection == "Профиль", searching: searchingMessages,
                searchResultsVisible: searchResultsVisible, navigationCanSearch: NavigationCanSearch,
                navigationSearchOpen: navigationSearchOpen, compactChannelsAllowed: selectedGuild is not null
            );
            if (beforeCompact != workspaceView.IsSidebarCompact) RebuildNavigation();
            messageList.Margin = new Thickness(narrow ? 16 : 28, 20);
            if (conversationHeaderTitle is not null)
                conversationHeaderTitle.FontSize = narrow ? 18 : 24;
            updateSearchLayout?.Invoke();
            if (conversationBack is not null)
                conversationBack.IsVisible = narrow;
        }
        finally
        {
            composingLayout = false;
        }
    }

    private void ShowEmptyConversation(string title, string description)
    {
        ResetMessageSearch();
        conversation.Children.Clear();
        var content = Column(Text(title, 24, strong: true));
        if (description.Length != 0)
            content.Children.Add(Text(description, 14, "secondary"));
        content.MaxWidth = 360;
        content.Margin = new Thickness(28);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        conversation.Children.Add(content);
    }

    private Control? WorkspaceActions()
    {
        if (selectedGuild is not null)
            return IconButton("SettingsOutlined", "Настройки пространства", () => Run(ShowSpace), compact: true);
        return navigationSection switch
        {
            "Чаты" => IconButton("ChatBubbleOutlineOutlined", "Новый чат", () => Run(CreateChat), compact: true),
            "Пространства" => IconButton("Add", "Создать пространство", () => Run(CreateGuild), compact: true),
            _ => null,
        };
    }
}
