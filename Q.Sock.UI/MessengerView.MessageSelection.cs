using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Q.Sock.Shared.Models;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private readonly HashSet<Guid> selectedMessages = [];
    private Border? selectionAnchor;

    private void EnableMessageSelection()
    {
        messageList.AddHandler(PointerPressedEvent, (_, args) =>
        {
            if (args.Pointer.Type != PointerType.Mouse ||
                !args.GetCurrentPoint(messageList).Properties.IsLeftButtonPressed)
                return;
            var row = MessageAt(args.GetPosition(messageList));
            if (!args.KeyModifiers.HasFlag(KeyModifiers.Control) && selectedMessages.Count > 0)
            {
                selectedMessages.Clear();
                UpdateMessageSelection();
            }
            selectionAnchor = row;
            if (row?.Tag is ChatMessage message && args.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _ = SelectMessage(message);
                selectionAnchor = null;
                args.Handled = true;
            }
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        messageList.AddHandler(PointerMovedEvent, (_, args) =>
        {
            if (selectionAnchor is not { } anchor ||
                !args.GetCurrentPoint(messageList).Properties.IsLeftButtonPressed ||
                MessageAt(args.GetPosition(messageList)) is not { } current || anchor == current)
                return;
            var first = messageList.Children.IndexOf(anchor);
            var last = messageList.Children.IndexOf(current);
            if (first < 0 || last < 0)
                return;
            selectedMessages.Clear();
            for (var i = Math.Min(first, last); i <= Math.Max(first, last); i++)
                if (messageList.Children[i] is Border { Tag: ChatMessage message } && message.Id != message.ClientOperationId)
                    selectedMessages.Add(message.Id);
            messageList.Focus();
            UpdateMessageSelection();
            args.Handled = true;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        messageList.AddHandler(PointerReleasedEvent, (_, _) => selectionAnchor = null,
            RoutingStrategies.Tunnel, handledEventsToo: true);
        messageList.Focusable = true;
        messageList.AddHandler(KeyDownEvent, async (_, args) =>
        {
            if (args.Key == Key.Escape && selectedMessages.Count > 0)
            {
                selectedMessages.Clear();
                UpdateMessageSelection();
                args.Handled = true;
            }
            if (args.Key == Key.C && selectedMessages.Count > 0 &&
                (args.KeyModifiers.HasFlag(KeyModifiers.Control) || args.KeyModifiers.HasFlag(KeyModifiers.Meta)))
            {
                args.Handled = true;
                await Run(() => CopyMessages(null));
            }
        }, RoutingStrategies.Tunnel);
    }

    private Border? MessageAt(Point position) =>
        messageList.Children.OfType<Border>().FirstOrDefault(row => row.Tag is ChatMessage message &&
            message.Id != message.ClientOperationId &&
            position.Y >= row.Bounds.Top && position.Y <= row.Bounds.Bottom);

    private Task SelectMessage(ChatMessage message)
    {
        if (!selectedMessages.Add(message.Id))
            selectedMessages.Remove(message.Id);
        UpdateMessageSelection();
        messageList.Focus();
        return Task.CompletedTask;
    }

    private async Task CopyMessages(ChatMessage? fallback)
    {
        var messages = messageList.Children.OfType<Border>().Select(row => row.Tag).OfType<ChatMessage>()
            .Where(message => selectedMessages.Contains(message.Id)).ToArray();
        if (messages.Length == 0 && fallback is not null)
            messages = [fallback];
        if (messages.Length > 0 && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            var value = messages.Length == 1 ? messages[0].Text :
                string.Join("\n\n", messages.Select(message => $"{message.SenderName}\n{message.Text}"));
            await clipboard.SetTextAsync(value);
        }
    }

    private void UpdateMessageSelection()
    {
        foreach (var row in messageList.Children.OfType<Border>())
        {
            if (row.Tag is not ChatMessage message) continue;
            row.Classes.Set("message-selected", selectedMessages.Contains(message.Id));
            if (selectedMessages.Count == 0) continue;
            foreach (var text in row.GetVisualDescendants().OfType<SelectableTextBlock>())
                if (text.SelectionStart != text.SelectionEnd)
                    text.SelectionEnd = text.SelectionStart;
        }
    }
}
