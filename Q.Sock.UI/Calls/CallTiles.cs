using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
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

    public void Add(string key, string name, string label, Guid id, Guid? version, MessengerClient client,
        Action<double, double>? volume = null, Action? openProfile = null)
    {
        if (tiles.ContainsKey(key)) return;
        var tile = new Tile(name, label, id, () => Expand(key), volume, openProfile);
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

    public void SetSpeaking(string key, bool speaking)
    {
        if (tiles.TryGetValue(key, out var tile))
            tile.Speaking.IsVisible = speaking;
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
            tile.View.Height = tile.View.Width = double.NaN;
            tile.View.HorizontalAlignment = HorizontalAlignment.Stretch;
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
        list.Columns = Math.Max(1, Math.Min(tiles.Count, (int)((width + 16) / 236)));
        var cellWidth = width / list.Columns - (list.Columns > 1 ? 16 : 0);
        var verticalMargin = tiles.Count > 1 ? 16 : 0;
        var fittingRows = tiles.Count == 2 && list.Columns == 1 ? 2 : 1;
        var availableHeight = Bounds.Height / fittingRows - verticalMargin;
        var cardWidth = Math.Min(cellWidth, Math.Max(150, availableHeight * 1.6));
        foreach (var tile in tiles.Values)
        {
            if (ReferenceEquals(tile, expanded)) continue;
            tile.View.Width = cardWidth;
            tile.View.Height = Math.Max(0, cardWidth) / 1.6;
            tile.View.HorizontalAlignment = HorizontalAlignment.Center;
            tile.View.Margin = new Thickness(list.Columns > 1 ? 8 : 0, 0,
                list.Columns > 1 ? 8 : 0, tiles.Count > 1 ? 16 : 0);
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
        private bool displayingScreen;
        private double zoom = 1;
        private double pinchStart = 1;
        public Border Speaking { get; } = new()
        {
            BorderBrush = Brushes.SeaGreen, BorderThickness = new Thickness(3),
            CornerRadius = new CornerRadius(12), IsHitTestVisible = false, IsVisible = false,
        };

        public Tile(string name, string label, Guid id, Action toggleExpanded, Action<double, double>? volume,
            Action? openProfile)
        {
            avatar = UiFactory.Avatar(name, id, AvatarKind.User, 62);
            avatar.Background = new SolidColorBrush(Color.FromArgb(85, 0, 0, 0));
            avatar.HorizontalAlignment = HorizontalAlignment.Center;
            avatar.VerticalAlignment = VerticalAlignment.Center;
            if (openProfile is not null)
            {
                avatar.Cursor = new Cursor(StandardCursorType.Hand);
                ToolTip.SetTip(avatar, name);
                avatar.Tapped += (_, args) =>
                {
                    args.Handled = true;
                    openProfile();
                };
            }
            backdrop = new Border { Background = new SolidColorBrush(Color.Parse(AvatarColors.For(id, AvatarKind.User))) };
            main.IsHitTestVisible = false;
            swap = UiFactory.Button("Переключить видео", () =>
            {
                cameraFirst = !cameraFirst;
                Refresh();
                return Task.CompletedTask;
            });
            swap.Classes.Add("call-control");
            swap.Content = new Border { Child = preview, CornerRadius = new CornerRadius(6), ClipToBounds = true };
            swap.Padding = new Thickness(0);
            swap.Margin = new Thickness(8);
            swap.Width = 96;
            swap.Height = 64;
            swap.HorizontalAlignment = HorizontalAlignment.Right;
            swap.VerticalAlignment = VerticalAlignment.Top;
            ToolTip.SetTip(swap, "Переключить камеру и демонстрацию");
            expand = UiFactory.IconButton("ZoomOutMap", "Развернуть", () =>
            {
                toggleExpanded();
                return Task.CompletedTask;
            }, compact: true);
            expand.Classes.Add("call-control");
            expand.Margin = new Thickness(8);
            expand.HorizontalAlignment = HorizontalAlignment.Right;
            expand.VerticalAlignment = VerticalAlignment.Bottom;
            if (OperatingSystem.IsAndroid()) ToolTip.SetTip(expand, null);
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
                Child = new Grid { Children = { backdrop, avatar, main, swap, caption, expand, Speaking } },
            };
            View.Bind(Border.BackgroundProperty, new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("panel"));
            View.GestureRecognizers.Add(new PinchGestureRecognizer());
            View.Pinch += (_, gesture) =>
            {
                if (!expanded || !displayingScreen) return;
                SetZoom(pinchStart * gesture.Scale);
                gesture.Handled = true;
            };
            View.PinchEnded += (_, _) => pinchStart = zoom;
            View.PointerWheelChanged += (_, wheel) =>
            {
                if (!expanded || !displayingScreen || !wheel.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
                SetZoom(zoom * Math.Pow(1.15, wheel.Delta.Y));
                wheel.Handled = true;
            };
            View.KeyDown += (_, key) =>
            {
                if (!expanded || !displayingScreen || !key.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
                if (key.Key is Key.OemPlus or Key.Add) SetZoom(zoom * 1.15);
                else if (key.Key is Key.OemMinus or Key.Subtract) SetZoom(zoom / 1.15);
                else if (key.Key is Key.D0 or Key.NumPad0) SetZoom(1);
                else return;
                key.Handled = true;
            };
            if (volume is not null)
            {
                var voice = new Slider { Minimum = 0, Maximum = 200, Value = 100, Width = 165 };
                var stream = new Slider { Minimum = 0, Maximum = 200, Value = 100, Width = 165 };
                var mute = new CheckBox { Content = "Заглушить участника" };
                var muteStream = new CheckBox { Content = "Выключить звук стрима" };
                void ChangeVolume() => volume(mute.IsChecked == true ? 0 : voice.Value / 100,
                    muteStream.IsChecked == true ? 0 : stream.Value / 100);
                voice.ValueChanged += (_, _) => ChangeVolume();
                stream.ValueChanged += (_, _) => ChangeVolume();
                mute.IsCheckedChanged += (_, _) => ChangeVolume();
                muteStream.IsCheckedChanged += (_, _) => ChangeVolume();
                var sound = UiFactory.IconButton("MoreHoriz", "Громкость участника", () => Task.CompletedTask, compact: true);
                sound.Classes.Add("call-control");
                if (OperatingSystem.IsAndroid()) ToolTip.SetTip(sound, null);
                sound.Flyout = new Flyout { Content = UiFactory.Column(UiFactory.Field("Голос, %", voice), mute,
                    UiFactory.Field("Стрим, %", stream), muteStream) };
                sound.HorizontalAlignment = HorizontalAlignment.Left;
                sound.VerticalAlignment = VerticalAlignment.Top;
                sound.Margin = new Thickness(6);
                ((Grid)View.Child!).Children.Add(sound);
            }
            Refresh();
        }

        public Border View { get; }
        public bool HasVideo => camera.Bitmap is not null || screen.Bitmap is not null;

        public void SetAvatar(Bitmap image)
        {
            portrait = image;
            avatar.Background = new ImageBrush { Source = image, Stretch = Stretch.UniformToFill };
            avatar.Child = null;
            avatar.ClipToBounds = true;
            using var sample = image.CreateScaledBitmap(new PixelSize(8, 8), BitmapInterpolationMode.HighQuality);
            using var target = new WriteableBitmap(new PixelSize(8, 8), new Vector(96, 96), PixelFormats.Bgra8888,
                AlphaFormat.Unpremul);
            using var pixels = target.Lock();
            sample.CopyPixels(pixels);
            var data = new byte[pixels.RowBytes * 8];
            Marshal.Copy(pixels.Address, data, 0, data.Length);
            int red = 0, green = 0, blue = 0, total = 0;
            for (var y = 0; y < 8; y++)
                for (var x = 0; x < 8; x++)
                {
                    var i = y * pixels.RowBytes + x * 4;
                    var alpha = data[i + 3];
                    blue += data[i] * alpha;
                    green += data[i + 1] * alpha;
                    red += data[i + 2] * alpha;
                    total += alpha;
                }
            if (total > 0) backdrop.Background = new SolidColorBrush(Color.FromRgb(
                (byte)(red / total), (byte)(green / total), (byte)(blue / total)));
        }

        public void Expand(bool value)
        {
            expanded = value;
            expand.Content = new MaterialIcon(value ? "ZoomInMap" : "ZoomOutMap", 20);
            var label = value ? "Свернуть видео" : "Развернуть видео";
            if (!OperatingSystem.IsAndroid()) ToolTip.SetTip(expand, label);
            Avalonia.Automation.AutomationProperties.SetName(expand, label);
            if (!value) SetZoom(1);
            Refresh();
        }

        public void Update(byte[]? cameraFrame, byte[]? screenFrame)
        {
            camera.Update(cameraFrame);
            screen.Update(screenFrame);
            Refresh();
        }

        private void SetZoom(double value)
        {
            zoom = Math.Clamp(value, 1, 4);
            main.RenderTransform = zoom == 1 ? null : new ScaleTransform(zoom, zoom);
            main.RenderTransformOrigin = new RelativePoint(.5, .5, RelativeUnit.Relative);
            pinchStart = zoom == 1 ? 1 : pinchStart;
        }

        private void Refresh()
        {
            var both = camera.Bitmap is not null && screen.Bitmap is not null;
            if (!both) cameraFirst = false;
            var showScreen = screen.Bitmap is not null && !cameraFirst;
            displayingScreen = showScreen;
            if (!showScreen && zoom > 1) SetZoom(1);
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
