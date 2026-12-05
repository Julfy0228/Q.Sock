using Avalonia;
using System.Runtime.CompilerServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace Q.Sock.UI;

public static class AttachmentInput
{
    private static readonly List<WeakReference<TextBox>> browserTargets = [];
    private static readonly ConditionalWeakTable<TextBox, Target> targets = new();
    private sealed class Target
    {
        public Func<Stream, string, Task> Upload { get; set; } = (_, _) => Task.CompletedTask;
        public int MaximumBytes { get; set; }
        public Func<bool> CanAttach { get; set; } = () => true;
        public string Context { get; set; } = "";
    }

    public static bool BrowserCanAttach => CurrentBrowserTarget() is not null;
    public static bool IsComposer(TextBox input) => targets.TryGetValue(input, out _);
    public static int BrowserMaximumBytes => CurrentBrowserTarget()?.MaximumBytes ?? 0;
    public static string BrowserContext => CurrentBrowserTarget()?.Context ?? "";

    public static async Task AttachBrowserFile(string context, string name, byte[] bytes)
    {
        if (CurrentBrowserTarget() is not { } target || target.Context != context) return;
        using var stream = new MemoryStream(bytes, writable: false);
        await target.Upload(stream, name);
    }

    private static Target? CurrentBrowserTarget()
    {
        browserTargets.RemoveAll(reference => !reference.TryGetTarget(out _));
        Target? visible = null;
        foreach (var reference in browserTargets)
        {
            if (!reference.TryGetTarget(out var input) || !input.IsEffectivelyVisible ||
                !input.IsEffectivelyEnabled || TopLevel.GetTopLevel(input) is null ||
                !targets.TryGetValue(input, out var target) || !target.CanAttach()) continue;
            if (input.IsFocused) return target;
            visible = target;
        }
        return visible;
    }

    internal static void Attach(TextBox input, Grid dropArea, Func<Stream, string, Task> upload,
        Func<Func<Task>, Task> run, int maximumMb, Func<bool>? canAttach = null)
    {
        var firstAttachment = !targets.TryGetValue(input, out var target);
        target ??= targets.GetOrCreateValue(input);
        target.Context = Guid.NewGuid().ToString("N");
        target.CanAttach = canAttach ?? (() => true);
        target.MaximumBytes = Math.Clamp(maximumMb, 1, 100) * 1024 * 1024;
        target.Upload = (stream, name) => run(() =>
        {
            if (stream.CanSeek && stream.Length > target.MaximumBytes)
                throw new HttpRequestException("Файл превышает лимит сервера.");
            return upload(stream, name);
        });
        async Task UploadFiles(IEnumerable<IStorageFile> files)
        {
            foreach (var file in files)
            {
                await using var stream = await file.OpenReadAsync();
                await target.Upload(stream, file.Name);
            }
        }

        if (OperatingSystem.IsBrowser())
        {
            if (firstAttachment) browserTargets.Add(new(input));
            return;
        }

        if (firstAttachment) input.PastingFromClipboard += async (_, args) =>
        {
            if (input.IsReadOnly || TopLevel.GetTopLevel(input)?.Clipboard is not { } clipboard) return;
            args.Handled = true;
            await run(async () =>
            {
                if (await clipboard.TryGetFilesAsync() is { Length: > 0 } files)
                    await UploadFiles(files.OfType<IStorageFile>());
                else if (await clipboard.TryGetBitmapAsync() is { } image)
                {
                    using var buffer = new MemoryStream();
                    image.Save(buffer, PngBitmapEncoderOptions.Default);
                    buffer.Position = 0;
                    await target.Upload(buffer, "Изображение.png");
                }
                else if (await clipboard.TryGetTextAsync() is { Length: > 0 } text)
                    input.RaiseEvent(new TextInputEventArgs { Text = text, RoutedEvent = InputElement.TextInputEvent });
            });
        };

        dropArea.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (input.IsFocused || input.IsReadOnly || !target.CanAttach() ||
                args.Source is TextBox || args.Key != Key.V ||
                args.KeyModifiers is not (KeyModifiers.Control or KeyModifiers.Meta))
                return;
            args.Handled = true;
            input.Focus();
            input.Paste();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        var dropHint = UiFactory.Surface(UiFactory.Text("Перетащите файл сюда", 16, strong: true), "accent",
            new Thickness(18), 12);
        dropHint.HorizontalAlignment = HorizontalAlignment.Center;
        dropHint.VerticalAlignment = VerticalAlignment.Center;
        dropHint.IsHitTestVisible = false;
        dropHint.IsVisible = false;
        dropHint.ZIndex = 5;
        Grid.SetRowSpan(dropHint, dropArea.RowDefinitions.Count);
        dropArea.Children.Add(dropHint);
        DragDrop.SetAllowDrop(dropArea, true);
        dropArea.AddHandler(DragDrop.DragOverEvent, (_, args) =>
        {
            dropHint.IsVisible = args.DataTransfer.Formats.Contains(DataFormat.File);
            args.DragEffects = dropHint.IsVisible ? DragDropEffects.Copy : DragDropEffects.None;
            args.Handled = true;
        });
        dropArea.AddHandler(DragDrop.DragLeaveEvent, (_, _) => dropHint.IsVisible = false);
        dropArea.AddHandler(DragDrop.DropEvent, async (_, args) =>
        {
            dropHint.IsVisible = false;
            if (args.DataTransfer.TryGetFiles() is not { Length: > 0 } files) return;
            args.Handled = true;
            await run(() => UploadFiles(files.OfType<IStorageFile>()));
        });
    }

    internal static bool IsPhoto(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".bmp";

    internal static async Task UploadPhoto(Stream source, string name, Func<Stream, string, Task> upload)
    {
        if (!IsPhoto(name))
        {
            await upload(source, name);
            return;
        }
        using var data = new MemoryStream();
        await source.CopyToAsync(data);
        data.Position = 0;
        using var codec = SKCodec.Create(data);
        if (codec is not null && (long)codec.Info.Width * codec.Info.Height <= 40_000_000)
        {
            using var image = SKBitmap.Decode(codec);
            if (image is not null)
            {
                var zoom = Math.Min(1, 1920d / Math.Max(image.Width, image.Height));
                using var resized = zoom < 1
                    ? image.Resize(new SKImageInfo(Math.Max(1, (int)(image.Width * zoom)),
                        Math.Max(1, (int)(image.Height * zoom))), new SKSamplingOptions(SKFilterMode.Linear))
                    : null;
                using var jpeg = (resized ?? image).Encode(SKEncodedImageFormat.Jpeg, 85);
                if (jpeg is not null && (jpeg.Size <= data.Length || Path.GetExtension(name).ToLowerInvariant() is not (".jpg" or ".jpeg")))
                {
                    await using var encoded = jpeg.AsStream();
                    await upload(encoded, Path.ChangeExtension(name, ".jpg"));
                    return;
                }
            }
        }
        data.Position = 0;
        await upload(data, name);
    }
}
