using System.Runtime.InteropServices.JavaScript;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Q.Sock.UI;

namespace Q.Sock.Browser;

public static partial class BrowserTextClipboard
{
    private static TextBox? focusedInput;

    internal static void Attach()
    {
        InputElement.GotFocusEvent.AddClassHandler<TextBox>((input, _) => focusedInput = input);
        InputElement.LostFocusEvent.AddClassHandler<TextBox>((input, _) =>
        {
            if (focusedInput == input)
                focusedInput = null;
        });
        TextBox.PastingFromClipboardEvent.AddClassHandler<TextBox>(async (input, args) =>
        {
            if (args.Handled || !CanInsert(input))
                return;
            args.Handled = true;
            var text = await ReadText(input.PasswordChar != '\0');
            if (CanInsert(input) && !string.IsNullOrEmpty(text))
            {
                input.Focus();
                Insert(input, text);
            }
        });
    }

    [JSExport]
    public static bool HasInput() => focusedInput is { } input && CanInsert(input);

    [JSExport]
    public static bool CanAttach() => AttachmentInput.BrowserCanAttach;
    [JSExport]
    public static bool CanPasteAttachment() => AttachmentInput.BrowserCanAttach &&
        (focusedInput is null || AttachmentInput.IsComposer(focusedInput));
    [JSExport]
    public static int MaximumAttachmentBytes() => AttachmentInput.BrowserMaximumBytes;

    [JSExport]
    public static string AttachmentContext() => AttachmentInput.BrowserContext;

    [JSExport]
    public static Task AttachFile(string context, string name, [JSMarshalAs<JSType.Array<JSType.Number>>] byte[] bytes) =>
        AttachmentInput.AttachBrowserFile(context, name, bytes);

    [JSExport]
    public static bool PasteText(string text)
    {
        if (focusedInput is not { } input || !CanInsert(input))
            return false;
        if (text.Length > 0)
            Insert(input, text);
        return true;
    }

    private static bool CanInsert(TextBox input) =>
        input.IsEffectivelyVisible && input.IsEffectivelyEnabled && !input.IsReadOnly && TopLevel.GetTopLevel(input) is not null;

    private static void Insert(TextBox input, string text) =>
        input.RaiseEvent(new TextInputEventArgs { Text = text, RoutedEvent = InputElement.TextInputEvent });

    [JSImport("readClipboardText", "qsock")]
    private static partial Task<string?> ReadText(bool sensitive);
}
