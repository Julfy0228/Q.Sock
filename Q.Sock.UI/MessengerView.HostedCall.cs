using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Q.Sock.Shared.Models;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    public Func<Uri, Action, Action, Action<bool>, Control>? CreateHostedCallView { private get; set; }
    private Control? hostedCallView;

    private async Task<bool> TryOpenHostedDirectCall(Guid callId)
    {
        if (CreateHostedCallView is not { } create || client is not { } source || Bounds.Width < 760)
            return false;
        var call = await source.Get<CallInfo>($"api/calls/{callId}");
        if (source != client || chats.FirstOrDefault(chat => chat.Id == call.ChatId) is not { Type: "direct" } chat)
            return false;

        CloseDialog();
        if (selectedChat?.Id != chat.Id || !showConversation) await SelectChat(chat);
        if (hostedCallView is not null && activeCallId == callId)
        {
            callMinimized = false;
            UpdateLayoutMode();
            return true;
        }
        await LeaveCall();
        var address = await IssueAddress(embedded: true);
        if (source != client) return true;
        activeCallId = callId;
        inlineCallChat = chat.Id;
        hostedCallView = create(address, () =>
        {
            if (activeCallId == callId) _ = Run(LeaveCall);
        }, () => _ = Run(async () =>
        {
            if (activeCallId != callId || source != client) return;
            await LeaveCall();
            if (openCallWindow is not null) await openCallWindow(callId, await IssueAddress(embedded: false));
        }), expanded =>
        {
            if (activeCallId != callId || source != client) return;
            callVideoExpanded = expanded;
            UpdateLayoutMode();
        });

        var resume = IconButton("OpenInFull", "Развернуть звонок", () => Run(() => OpenCall(callId)), compact: true);
        var dockTitle = Ellipsis(chat.Name, 14, strong: true);
        minimizedCallBar = Surface(Row(resume, dockTitle), "chrome", new Thickness(8));
        minimizedCallBar.SizeChanged += (_, args) => dockTitle.IsVisible = args.NewSize.Width >= 180;
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8, 0) };
        heading.Children.Add(Text(chat.Name, 14, strong: true));
        var minimize = IconButton("CloseFullscreen", "Свернуть звонок", MinimizeCall, compact: true);
        Grid.SetColumn(minimize, 1);
        heading.Children.Add(minimize);
        var frame = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        frame.Children.Add(heading);
        Grid.SetRow(hostedCallView, 1);
        frame.Children.Add(hostedCallView);
        callOverlay = Surface(frame, "chrome");
        workspaceView.SetInlineCall(callOverlay);
        UpdateLayoutMode();
        return true;

        async Task<Uri> IssueAddress(bool embedded)
        {
            var bridge = await source.Post<System.Text.Json.JsonElement>($"api/auth/bridge?callId={callId}");
            var query = embedded ? "?embeddedCall=1" : "";
            return new Uri(source.Server, $"avalonia/index.html{query}#launch={bridge.GetProperty("code").GetString()}");
        }
    }
}
