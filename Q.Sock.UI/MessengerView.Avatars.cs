using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Q.Sock.Core;
using Q.Sock.Shared.Models;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private readonly Dictionary<(Guid Id, Guid Version), Task<Bitmap?>> avatarImages = [];

    private Border UserAvatar(string name, Guid id, Guid? version, double size = 42)
    {
        var holder = Avatar(name, id, AvatarKind.User, size);
        if (version is { } current && client is { } source)
            _ = SetPortrait(holder, source, id, current);
        return holder;
    }

    private async Task SetPortrait(Border holder, MessengerClient source, Guid id, Guid version)
    {
        var key = (id, version);
        if (!avatarImages.TryGetValue(key, out var load))
        {
            if (avatarImages.Count >= 180)
                avatarImages.Clear();
            avatarImages[key] = load = LoadPortrait(source, id, version);
        }
        if (await load is { } image && client == source)
        {
            holder.ClipToBounds = true;
            holder.Background = new ImageBrush { Source = image, Stretch = Stretch.UniformToFill };
            holder.Child = null;
        }
    }

    private static async Task<Bitmap?> LoadPortrait(MessengerClient source, Guid id, Guid version)
    {
        try
        {
            using var stream = new MemoryStream(await source.Download($"api/avatars/{id}/{version}"));
            return new Bitmap(stream);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private Task ShowAvatarSettings()
    {
        var actions = Column(IconButton("PhotoLibraryOutlined", "Выбрать изображение", () => Run(SetAvatar)));
        if (profile?.AvatarVersion is not null)
        {
            var remove = IconButton("DeleteOutlineOutlined", "Удалить аватар", () => Run(RemoveAvatar));
            remove.Classes.Add("danger");
            actions.Children.Add(remove);
        }
        return ShowDialog("Аватар", actions);
    }

    private async Task SetAvatar()
    {
        if (client is not { } source || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = "Выберите аватар", AllowMultiple = false,
            FileTypeFilter = [FilePickerFileTypes.ImageAll],
        });
        if (files.Count == 0)
            return;
        await using var file = await files[0].OpenReadAsync();
        using var original = new MemoryStream();
        var buffer = new byte[8192];
        int read;
        while ((read = await file.ReadAsync(buffer)) > 0)
        {
            if (original.Length + read > 8 * 1024 * 1024)
                throw new InvalidDataException("Изображение должно быть до 8 МБ.");
            original.Write(buffer, 0, read);
        }
        original.Position = 0;
        using var image = new Bitmap(original);
        var size = image.PixelSize;
        var scale = Math.Min(1, 256d / Math.Max(size.Width, size.Height));
        using var thumbnail = image.CreateScaledBitmap(new PixelSize(
            Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))
        ), BitmapInterpolationMode.HighQuality);
        using var png = new MemoryStream();
        thumbnail.Save(png, PngBitmapEncoderOptions.Default);
        png.Position = 0;
        await source.Upload<System.Text.Json.JsonElement>("api/avatars/me", png, "avatar.png");
        await RefreshProfileAvatar(source);
        CloseDialog();
    }

    private async Task RemoveAvatar()
    {
        if (client is not { } source)
            return;
        await source.Mutate("api/avatars/me", HttpMethod.Delete);
        await RefreshProfileAvatar(source);
        CloseDialog();
    }

    private async Task RefreshProfileAvatar(MessengerClient source)
    {
        var updated = await source.Get<Profile>("api/me");
        if (client == source)
        {
            profile = updated;
            RebuildNavigation();
        }
    }
}
