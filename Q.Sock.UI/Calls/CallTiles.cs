using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Q.Sock.Core;

namespace Q.Sock.UI.Calls;

public sealed class CallTiles : Grid
{
    private readonly Dictionary<string, Tile> tiles = [];
    private readonly UniformGrid list = new() { Columns = 1, VerticalAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer scroll;
    private readonly ContentControl focus = new()
    {
        IsVisible = false,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
    };
    private Tile? expanded;
    public bool IsExpanded => expanded is not null;
    public event Action? ExpansionChanged;

    public CallTiles()
    {
        scroll = new ScrollViewer { Content = list };
        Children.Add(scroll);
        Children.Add(focus);
        SizeChanged += (_, _) => Resize();
    }

    public void Add(string key, string name, string label, Guid id, Guid? version, MessengerClient client)
    {
        if (tiles.ContainsKey(key)) return;
        var tile = new Tile(name, label, id, () => Expand(key));
        tiles.Add(key, tile);
        list.Children.Add(tile.View);
        Resize();
        if (version is { } avatarVersion) _ = LoadAvatar(tile, client, id, avatarVersion);
    }

    private async Task LoadAvatar(Tile tile, MessengerClient client, Guid id, Guid version)
    {
        var image = await MessengerView.LoadPortrait(client, id, version);
        if (image is null) return;
        if (!tiles.ContainsValue(tile))
        {
            image.Dispose();
            return;
        }
        tile.SetAvatar(image);
    }

    public void Remove(string key)
    {
        if (!tiles.Remove(key, out var tile)) return;
        if (ReferenceEquals(expanded, tile)) Expand(key);
        list.Children.Remove(tile.View);
        tile.Dispose();
        Resize();
    }

    public void Clear()
    {
        foreach (var key in tiles.Keys.ToArray()) Remove(key);
    }

    // Null means there is no new frame. An empty packet means the stream stopped.
    public void Update(string key, byte[]? camera, byte[]? screen)
    {
        if ((camera is null && screen is null) || !tiles.TryGetValue(key, out var tile)) return;
        tile.Update(camera, screen);
        if (ReferenceEquals(expanded, tile) && !tile.HasVideo) Expand(key);
    }

    private void Expand(string key)
    {
        var wasExpanded = IsExpanded;
        var next = tiles.GetValueOrDefault(key);
        if (expanded is { } previous)
        {
            focus.Content = null;
            previous.Expand(false);
            if (tiles.ContainsValue(previous))
            {
                var index = tiles.Values.TakeWhile(tile => !ReferenceEquals(tile, previous)).Count();
                list.Children.Insert(index, previous.View);
            }
        }
        expanded = next is { HasVideo: true } && !ReferenceEquals(expanded, next) ? next : null;
        if (expanded is { } tile)
        {
            list.Children.Remove(tile.View);
            tile.Expand(true);
            tile.View.Height = double.NaN;
            tile.View.Margin = new Thickness(0);
            focus.Content = tile.View;
        }
        focus.IsVisible = expanded is not null;
        scroll.IsVisible = expanded is null;
        Resize();
        if (wasExpanded != IsExpanded) ExpansionChanged?.Invoke();
    }

    private void Resize()
    {
        var width = Bounds.Width;
        if (width <= 0) return;
        list.Columns = Math.Max(1, Math.Min(tiles.Count, (int)(width / 300)));
        var height = Math.Clamp((width / list.Columns - 10) * 0.625, 160, 360);
        foreach (var tile in tiles.Values)
        {
            if (ReferenceEquals(tile, expanded)) continue;
            tile.View.Height = height;
            tile.View.Margin = new Thickness(list.Columns > 1 ? 5 : 0, 0,
                list.Columns > 1 ? 5 : 0, 10);
        }
    }

    private sealed class Tile : IDisposable
    {
        private readonly Border avatar;
        private readonly Border backdrop;
        private readonly Image main = new();
        private readonly Image preview = new() { Stretch = Stretch.UniformToFill };
        private readonly Button swap;
        private readonly Button expand;
        private readonly Picture camera = new();
        private readonly Picture screen = new();
        private Bitmap? portrait;
        private bool cameraFirst;
        private bool expanded;

        public Tile(string name, string label, Guid id, Action toggleExpanded)
        {
            avatar = UiFactory.Avatar(name, id, AvatarKind.User, 62);
            avatar.HorizontalAlignment = HorizontalAlignment.Center;
            avatar.VerticalAlignment = VerticalAlignment.Center;
            backdrop = new Border { Background = new SolidColorBrush(Color.Parse(AvatarColors.For(id, AvatarKind.User))) };
            main.IsHitTestVisible = false;
            swap = UiFactory.Button("Переключить видео", () =>
            {
                cameraFirst = !cameraFirst;
                Refresh();
                return Task.CompletedTask;
            });
            swap.Content = new Border { Child = preview, CornerRadius = new CornerRadius(6), ClipToBounds = true };
            swap.Padding = new Thickness(0);
            swap.Margin = new Thickness(8);
            swap.Width = 96;
            swap.Height = 64;
            swap.HorizontalAlignment = HorizontalAlignment.Right;
            swap.VerticalAlignment = VerticalAlignment.Top;
            ToolTip.SetTip(swap, "Переключить камеру и демонстрацию");
            expand = UiFactory.Button("Развернуть", () =>
            {
                toggleExpanded();
                return Task.CompletedTask;
            });
            expand.Margin = new Thickness(8);
            expand.HorizontalAlignment = HorizontalAlignment.Right;
            expand.VerticalAlignment = VerticalAlignment.Bottom;
            var caption = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(219, 23, 26, 34)),
                Child = new TextBlock { Text = label, Foreground = Brushes.White, FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis },
                MaxWidth = 160,
                Padding = new Thickness(8, 4),
                Margin = new Thickness(8),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            View = new Border
            {
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Child = new Grid { Children = { backdrop, avatar, main, swap, caption, expand } },
            };
            Refresh();
        }

        public Border View { get; }
        public bool HasVideo => camera.Bitmap is not null || screen.Bitmap is not null;

        public void SetAvatar(Bitmap image)
        {
            portrait = image;
            avatar.Background = new ImageBrush { Source = image, Stretch = Stretch.UniformToFill };
            avatar.Child = null;
        }

        public void Expand(bool value)
        {
            expanded = value;
            expand.Content = value ? "Свернуть" : "Развернуть";
            Refresh();
        }

        public void Update(byte[]? cameraFrame, byte[]? screenFrame)
        {
            camera.Update(cameraFrame);
            screen.Update(screenFrame);
            Refresh();
        }

        private void Refresh()
        {
            var both = camera.Bitmap is not null && screen.Bitmap is not null;
            if (!both) cameraFirst = false;
            var showScreen = screen.Bitmap is not null && !cameraFirst;
            main.Source = showScreen ? screen.Bitmap : camera.Bitmap;
            main.Stretch = expanded || showScreen ? Stretch.Uniform : Stretch.UniformToFill;
            main.IsVisible = HasVideo;
            backdrop.IsVisible = !HasVideo;
            avatar.IsVisible = !HasVideo;
            swap.IsVisible = both && !expanded;
            preview.Source = swap.IsVisible ? (showScreen ? camera.Bitmap : screen.Bitmap) : null;
            preview.Stretch = showScreen ? Stretch.UniformToFill : Stretch.Uniform;
            expand.IsVisible = HasVideo;
            main.InvalidateVisual();
            preview.InvalidateVisual();
        }

        public void Dispose()
        {
            main.Source = preview.Source = null;
            camera.Update([]);
            screen.Update([]);
            avatar.Background = null;
            portrait?.Dispose();
        }
    }

    private sealed class Picture
    {
        public WriteableBitmap? Bitmap { get; private set; }

        public void Update(byte[]? frame)
        {
            if (frame is null) return;
            if (frame.Length == 0)
            {
                Bitmap?.Dispose();
                Bitmap = null;
                return;
            }
            if (frame.Length < 4) return;
            var width = BinaryPrimitives.ReadUInt16LittleEndian(frame);
            var height = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(2));
            if (width is 0 or > 1280 || height is 0 or > 1280 || frame.Length != 4 + width * height * 4) return;
            var size = new PixelSize(width, height);
            if (Bitmap is null || Bitmap.PixelSize != size)
            {
                Bitmap?.Dispose();
                Bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormats.Bgra8888, AlphaFormat.Opaque);
            }
            using var buffer = Bitmap.Lock();
            var bytes = width * 4;
            if (buffer.RowBytes == bytes)
                Marshal.Copy(frame, 4, buffer.Address, bytes * height);
            else
                for (var y = 0; y < height; y++)
                    Marshal.Copy(frame, 4 + y * bytes, buffer.Address + y * buffer.RowBytes, bytes);
        }
    }
}
