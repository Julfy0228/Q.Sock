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

    private Border SavedAvatar(SavedAccount saved)
    {
        if (saved.Portrait is not { } portrait)
            return Surface(new MaterialIcon("PersonOutlineOutlined", 20), "surface", new Thickness(6), 16);

        var avatar = Avatar(portrait.Name, portrait.UserId, AvatarKind.User, 32);
        if (portrait.Thumbnail is not { Length: > 0 and <= 49152 } thumbnail)
            return avatar;
        try
        {
            using var stream = new MemoryStream(thumbnail);
            avatar.Background = new ImageBrush { Source = new Bitmap(stream), Stretch = Stretch.UniformToFill };
            avatar.ClipToBounds = true;
            avatar.Child = null;
        }
        catch (Exception exception) when (exception is IOException or ArgumentException or InvalidOperationException)
        {
            // Fall back to initials if a cached image can no longer be decoded.
        }
        return avatar;
    }

    private async Task SaveAccountPortrait(SavedAccount saved, MessengerClient source, Profile current)
    {
        var name = string.IsNullOrWhiteSpace(current.DisplayName) ? current.UserName : current.DisplayName;
        var version = current.AvatarVersion;
        var previous = saved.Portrait;
        if (previous?.UserId == current.Id && previous.Version == version && previous.Name == name
            && (version is null || previous.Thumbnail is not null))
            return;

        byte[]? thumbnail = null;
        if (version is Guid avatarVersion)
        {
            using var image = await LoadPortrait(source, current.Id, avatarVersion);
            if (image is not null)
            {
                var size = image.PixelSize;
                var scale = Math.Min(1, 96d / Math.Max(size.Width, size.Height));
                using var resized = image.CreateScaledBitmap(new PixelSize(
                    Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale))),
                    BitmapInterpolationMode.HighQuality);
                using var thumbnailStream = new MemoryStream();
                resized.Save(thumbnailStream, PngBitmapEncoderOptions.Default);
                if (thumbnailStream.Length <= 49152)
                    thumbnail = thumbnailStream.ToArray();
            }
        }
        if (client != source || !accounts.Contains(saved) || profile?.Id != current.Id || profile.AvatarVersion != version)
            return;
        saved.Portrait = new(current.Id, version, name, thumbnail);
        await accountRepository.SaveAsync(accounts);
    }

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

    internal static async Task<Bitmap?> LoadPortrait(MessengerClient source, Guid id, Guid version)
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
            if (account is { } saved)
                await SaveAccountPortrait(saved, source, updated);
        }
    }
}
