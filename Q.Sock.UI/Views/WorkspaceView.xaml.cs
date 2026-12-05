using Avalonia;
using Avalonia.Controls;

namespace Q.Sock.UI.Views;

public partial class WorkspaceView : UserControl
{
    public WorkspaceView()
    {
        InitializeComponent();
        InlineCallSplitter.DragCompleted += (_, _) =>
        {
            inlineCallHeight = ConversationFrame.RowDefinitions[0].Height.Value;
            InlineCallHeightChanged?.Invoke();
        };
        SidebarSplitter.DragCompleted += (_, _) => SaveWidth(left: true);
        DetailsSplitter.DragCompleted += (_, _) => SaveWidth(left: false);
        SidebarSplitter.KeyUp += (_, args) =>
        {
            if (args.Key is Avalonia.Input.Key.Left or Avalonia.Input.Key.Right)
                SaveWidth(left: true);
        };
        DetailsSplitter.KeyUp += (_, args) =>
        {
            if (args.Key is Avalonia.Input.Key.Left or Avalonia.Input.Key.Right)
                SaveWidth(left: false);
        };
        Avalonia.Automation.AutomationProperties.SetName(SidebarSplitter, "Ширина списка чатов и каналов");
        Avalonia.Automation.AutomationProperties.SetName(DetailsSplitter, "Ширина правой панели");
        ViewPreview.Configure(this);
        SearchIconHost.Content = new MaterialIcon("Search", 22);
        OpenSidebarSearch.Content = new MaterialIcon("Search", 20);
        CloseSidebarSearch.Content = new MaterialIcon("Close", 20);
        OpenSidebarSearch.Click += (_, _) => SearchToggleRequested?.Invoke(true);
        CloseSidebarSearch.Click += (_, _) => SearchToggleRequested?.Invoke(false);
        StatusText.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBlock.TextProperty)
                StatusText.IsVisible = !string.IsNullOrWhiteSpace(StatusText.Text);
        };
        if (Design.IsDesignMode)
            SizeChanged += (_, _) => SetLayout(Bounds.Width, false, true);
    }

    internal const double WideLayoutWidth = 1100;
    private const double RailWidth = 72;
    private const double SplitterWidth = 6;
    private const double MinimumPanelWidth = 200;
    private const double CompactSidebarWidth = 78;
    private const double CompactSidebarThreshold = 155;
    private const double MinimumConversationWidth = 400;
    private const double MaximumPanelWidth = 640;

    internal PanelPreferences Panels { get; set; } = new();
    public event Action? PanelPreferencesChanged;
    internal event Action? InlineCallHeightChanged;
    internal bool InlineCallUsesSideChat => ConversationFrame.Bounds.Height >= 420 &&
        inlineCallHeight >= ConversationFrame.Bounds.Height * .66;
    public event Action<bool>? SearchToggleRequested;
    internal bool IsSidebarCompact { get; private set; }
    private bool canCompactSidebar;
    private double inlineCallHeight = 340;

    private void SaveWidth(bool left)
    {
        if (!(left ? SidebarSplitter : DetailsSplitter).IsVisible)
            return;
        var width = WorkspaceGrid.ColumnDefinitions[left ? 1 : 5].Width.Value;
        if (left)
            Panels = canCompactSidebar
                ? Panels with { SidebarVisible = true, SidebarWidth = width < CompactSidebarThreshold
                    ? CompactSidebarWidth : Math.Max(MinimumPanelWidth, width) }
                : Panels with { SidebarVisible = width >= 72, SidebarWidth = width >= 72
                    ? Math.Max(MinimumPanelWidth, width) : Panels.SidebarWidth };
        else
            Panels = Panels with { DetailsWidth = width };
        PanelPreferencesChanged?.Invoke();
    }

    internal sealed record PanelPreferences(
        double? SidebarWidth = null,
        double? DetailsWidth = null,
        bool SidebarVisible = true,
        bool? MembersVisible = null,
        bool SearchResultsVisible = true
    );

    public Grid Workspace => WorkspaceGrid;
    public StackPanel RailItems => RailItemsPanel;
    public StackPanel Navigation => NavigationPanel;
    public ScrollViewer NavigationScroller => NavigationScroll;
    public StackPanel Members => MemberListPanel;
    public StackPanel SearchResults => SearchResultsPanel;
    public Grid Conversation => ConversationPanel;
    public Grid Activity => ActivityPanel;
    public TextBlock Status => StatusText;
    public TextBlock SidebarTitle => SidebarTitleText;
    public TextBox Search => SearchInput;
    public Grid BottomNavigation => BottomNavigationGrid;
    public Border SearchBackground => SearchSurface;

    public void SetBackAction(Control? action)
    {
        SidebarBackHost.Content = action;
        SidebarBackHost.IsVisible = action is not null;
    }

    public void SetActions(Control? sidebar) => SidebarActionsHost.Content = sidebar;

    public void SetCallDock(Control? dock)
    {
        CallDockHost.Content = dock;
        CallDockHost.IsVisible = dock is not null;
    }

    internal bool HasInlineCall(Control control) => ReferenceEquals(InlineCallHost.Content, control);

    internal void SetInlineCall(Control? call)
    {
        if (ReferenceEquals(InlineCallHost.Content, call)) return;
        InlineCallHost.Content = call;
        SetInlineCallPresentation(call is not null, false);
    }

    internal void SetInlineCallPresentation(bool visible, bool expanded)
    {
        if (InlineCallHost.IsVisible == visible && ConversationPanel.IsVisible == !expanded &&
            InlineCallSplitter.IsVisible == (visible && !expanded)) return;
        InlineCallHost.IsVisible = visible;
        InlineCallSplitter.IsVisible = visible && !expanded;
        ConversationPanel.IsVisible = !expanded;
        var rows = ConversationFrame.RowDefinitions;
        rows[0].MinHeight = visible && !expanded ? 260 : 0;
        rows[0].MaxHeight = visible && !expanded ? Math.Max(260, Bounds.Height - 100) : double.PositiveInfinity;
        rows[0].Height = expanded ? GridLength.Star :
            new GridLength(visible ? Math.Clamp(inlineCallHeight, 260, rows[0].MaxHeight) : 0);
        rows[1].Height = new GridLength(InlineCallSplitter.IsVisible ? 6 : 0);
        rows[2].Height = expanded ? new GridLength(0) : GridLength.Star;
    }

    public static bool ShowsMembers(double width, bool? requested) => requested ?? width >= 1200;

    public void SetLayout(
        double width, bool showingConversation, bool directChat, bool? membersOpen = null,
        bool profilePage = false, bool searching = false, bool searchResultsVisible = true,
        bool navigationCanSearch = false, bool navigationSearchOpen = false, bool compactChannelsAllowed = false
    )
    {
        var narrow = width < 760;
        var wide = width >= WideLayoutWidth;
        var dockActivity = ActivityPanel.IsVisible;
        var showDetails = !dockActivity && showingConversation && (wide && searching
            ? searchResultsVisible
            : !directChat && ShowsMembers(width, wide ? Panels.MembersVisible ?? membersOpen : membersOpen));
        var dockDetails = wide && showDetails && !profilePage;
        var profileOnly = profilePage && !dockActivity;
        canCompactSidebar = wide && compactChannelsAllowed && !profilePage;
        var showSidebar = profilePage || (narrow ? !showingConversation : !wide || canCompactSidebar || Panels.SidebarVisible);
        IsSidebarCompact = canCompactSidebar && (!Panels.SidebarVisible || Panels.SidebarWidth is < CompactSidebarThreshold);
        SidebarHeader.IsVisible = !IsSidebarCompact;
        StatusText.IsVisible = !IsSidebarCompact && !string.IsNullOrWhiteSpace(StatusText.Text);
        NavigationPanel.Margin = IsSidebarCompact ? new Thickness(5, 8) : new Thickness(12, 8);
        RailPanel.IsVisible = !narrow;
        SidebarPanel.IsVisible = showSidebar;
        ConversationFrame.IsVisible = !dockActivity && !profilePage && (!narrow || showingConversation) && (!showDetails || dockDetails);
        MembersPanel.IsVisible = showDetails && !profilePage;
        MemberListPanel.IsVisible = !(wide && searching);
        SearchResultsPanel.IsVisible = wide && searching;
        BottomBar.IsVisible = narrow && !showingConversation;

        SidebarSplitter.IsVisible = wide && !profilePage;
        DetailsSplitter.IsVisible = dockDetails;
        var sidebarWidth = !narrow && showSidebar && !profileOnly
            ? wide && Panels.SidebarWidth is double saved
                ? IsSidebarCompact ? CompactSidebarWidth : Math.Clamp(saved, MinimumPanelWidth, MaximumPanelWidth)
                : Math.Clamp(width * .26, 280, 360)
            : 0;
        if (IsSidebarCompact) sidebarWidth = CompactSidebarWidth;
        var detailsWidth = dockDetails
            ? Math.Clamp(Panels.DetailsWidth ?? 300, MinimumPanelWidth, MaximumPanelWidth)
            : 0;
        var spaceForPanels = width - RailWidth - MinimumConversationWidth
            - (SidebarSplitter.IsVisible ? SplitterWidth : 0) - (DetailsSplitter.IsVisible ? SplitterWidth : 0);
        if (wide && sidebarWidth + detailsWidth > spaceForPanels)
        {
            if (sidebarWidth > 0 && !IsSidebarCompact)
                sidebarWidth = Math.Clamp(spaceForPanels - detailsWidth, MinimumPanelWidth, sidebarWidth);
            if (detailsWidth > 0)
                detailsWidth = Math.Clamp(spaceForPanels - sidebarWidth, MinimumPanelWidth, detailsWidth);
        }

        var columns = WorkspaceGrid.ColumnDefinitions;
        columns[0].Width = narrow ? GridLength.Star : new GridLength(RailWidth);
        columns[1].MinWidth = SidebarSplitter.IsVisible && canCompactSidebar ? CompactSidebarWidth : 0;
        columns[1].MaxWidth = MaximumPanelWidth;
        columns[1].Width = new GridLength(sidebarWidth);
        columns[2].Width = new GridLength(SidebarSplitter.IsVisible ? SplitterWidth : 0);
        columns[3].MinWidth = wide && !profilePage ? MinimumConversationWidth : 0;
        columns[3].Width = narrow ? new GridLength(0) : GridLength.Star;
        columns[4].Width = new GridLength(DetailsSplitter.IsVisible ? SplitterWidth : 0);
        columns[5].MinWidth = dockDetails ? MinimumPanelWidth : 0;
        columns[5].MaxWidth = MaximumPanelWidth;
        columns[5].Width = new GridLength(detailsWidth);
        Grid.SetColumn(SidebarPanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(SidebarPanel, profileOnly && !narrow ? 3 : 1);
        NavigationPanel.Width = profileOnly && !narrow ? Math.Min(540, width - 96) : double.NaN;
        NavigationPanel.HorizontalAlignment = profileOnly && !narrow
            ? Avalonia.Layout.HorizontalAlignment.Center
            : Avalonia.Layout.HorizontalAlignment.Stretch;
        var searchInHeader = navigationCanSearch && navigationSearchOpen;
        SidebarHeading.IsVisible = !searchInHeader;
        SidebarHeading.ColumnSpacing = SidebarBackHost.Content is Control { IsVisible: true } ? 6 : 0;
        Grid.SetColumnSpan(SidebarHeading, 2);
        OpenSidebarSearch.IsVisible = navigationCanSearch && !searchInHeader;
        CloseSidebarSearch.IsVisible = searchInHeader;
        SidebarActionsHost.IsVisible = !searchInHeader;
        SearchSurface.IsVisible = searchInHeader;
        // Paint the conversation beneath the transparent drag targets.
        Grid.SetColumn(ConversationFrame, narrow ? 0 : wide ? 2 : 3);
        Grid.SetColumnSpan(ConversationFrame, wide ? 3 : 1);
        var dockInSidebar = !narrow && showSidebar && !IsSidebarCompact;
        var dockInRail = !narrow && !dockInSidebar && CallDockHost.IsVisible;
        Grid.SetRowSpan(RailPanel, dockInRail ? 1 : 2);
        var callAboveConversation = CallDockHost.IsVisible && narrow;
        Grid.SetRowSpan(ConversationFrame, callAboveConversation ? 1 : 2);
        Grid.SetRowSpan(ActivityPanel, callAboveConversation ? 1 : 2);
        Grid.SetRowSpan(MembersPanel, narrow ? 1 : 2);
        Grid.SetColumn(CallDockHost, dockInSidebar ? 1 : 0);
        Grid.SetColumn(ActivityPanel, wide ? 2 : 3);
        Grid.SetColumnSpan(ActivityPanel, wide ? 4 : 3);
        Grid.SetColumn(MembersPanel, dockDetails ? 5 : narrow ? 0 : 3);
    }
}
