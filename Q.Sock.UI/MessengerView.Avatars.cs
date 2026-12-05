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
    private readonly Dictionary<(Guid Id, Guid Version), Task<Bitmap?>> spaceAvatarImages = [];
    private readonly Dictionary<Guid, List<WeakReference<Border>>> presenceBadges = [];
    private readonly Dictionary<Guid, UserPresenceInfo> knownPresence = [];
    private readonly Avalonia.Threading.DispatcherTimer presenceTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private bool readingPresence;
    private bool presenceQueued;

    private async Task RefreshUserPresence()
    {
        if (readingPresence || showingLogin || client is not { } source) return;
        readingPresence = true;
        try
        {
            foreach (var (id, badges) in presenceBadges.ToArray())
            {
                badges.RemoveAll(reference => !reference.TryGetTarget(out var badge) ||
                    TopLevel.GetTopLevel(badge) is null);
                if (badges.Count == 0)
                {
                    presenceBadges.Remove(id);
                    knownPresence.Remove(id);
                }
            }
            foreach (var ids in presenceBadges.Keys.ToArray().Chunk(100))
            {
                var states = await source.Post<UserPresenceInfo[]>("api/presence", ids);
                if (client != source) return;
                var byUser = states.ToDictionary(state => state.UserId);
                foreach (var id in ids)
                {
                    var state = byUser.GetValueOrDefault(id);
                    if (state is null) knownPresence.Remove(id);
                    else knownPresence[id] = state;
                    if (presenceBadges.TryGetValue(id, out var badges))
                        foreach (var reference in badges)
                            if (reference.TryGetTarget(out var badge))
                                UpdatePresenceBadge(badge, state);
                }
            }
        }
        catch (HttpRequestException)
        {
            // Presence is optional for clients connecting to an older server.
        }
        finally
        {
            readingPresence = false;
            if (presenceQueued)
            {
                presenceQueued = false;
                QueuePresenceRefresh();
            }
        }
    }

    private void QueuePresenceRefresh()
    {
        if (presenceQueued || client is null || showingLogin) return;
        presenceQueued = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (readingPresence) return;
            presenceQueued = false;
            _ = RefreshUserPresence();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private static string PresenceLabel(UserPresenceInfo? state) =>
        state?.IsOnline == true ? "В сети" : state?.LastSeenUtc is { } time
            ? $"Последний визит {time.ToLocalTime():dd.MM.yyyy HH:mm}" : "Статус недоступен";

    private void UpdatePresenceBadge(Border badge, UserPresenceInfo? state)
    {
        if (badge.Tag is Guid[] members)
        {
            var known = members.Select(id => knownPresence.GetValueOrDefault(id)).OfType<UserPresenceInfo>().ToArray();
            badge.IsVisible = known.Length > 0;
            var count = known.Count(person => person.IsOnline);
            badge.Background = count > 0 ? Brushes.SeaGreen : Brushes.Gray;
            if (badge.Parent is Grid group)
                Avalonia.Automation.AutomationProperties.SetHelpText(group, count > 0 ? "Есть участники в сети" : "Участники не в сети");
            return;
        }
        badge.IsVisible = state is not null;
        badge.Background = state?.IsOnline == true ? Brushes.SeaGreen : Brushes.Gray;
        if (badge.Parent is Grid grid && grid.Parent is Border avatar)
        {
            ToolTip.SetTip(avatar, state is null ? null : PresenceLabel(state));
            Avalonia.Automation.AutomationProperties.SetHelpText(avatar, PresenceLabel(state));
        }
    }

    private void TrackPresence(Border badge, params Guid[] users)
    {
        badge.AttachedToVisualTree += (_, _) =>
        {
            foreach (var id in users)
            {
                if (!presenceBadges.TryGetValue(id, out var badges))
                {
                    presenceBadges[id] = badges = [];
                    if (!knownPresence.ContainsKey(id)) QueuePresenceRefresh();
                }
                if (!badges.Any(reference => reference.TryGetTarget(out var existing) && existing == badge))
                    badges.Add(new(badge));
            }
            UpdatePresenceBadge(badge, knownPresence.GetValueOrDefault(users[0]));
        };
        UpdatePresenceBadge(badge, knownPresence.GetValueOrDefault(users[0]));
    }

    private Border SpaceAvatar(GuildInfo guild)
    {
        var holder = Avatar(guild.Name, guild.Id, AvatarKind.Space, 36);
        if (guild.AvatarVersion is { } version && client is { } source)
            _ = SetPortrait(holder, source, guild.Id, version, space: true);
        return holder;
    }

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

    private Border UserAvatar(string name, Guid id, Guid? version, double size = 42, bool interactive = true, bool showPresence = true, Func<Task>? openProfile = null)
    {
        var holder = Avatar(name, id, AvatarKind.User, size);
        if (version is { } current && client is { } source)
            _ = SetPortrait(holder, source, id, current);
        if (interactive && id != Guid.Empty && id != profile?.Id)
            holder.Tapped += async (_, e) =>
            {
                e.Handled = true;
                await Run(openProfile ?? (() => OpenPersonCard(name, id, version)));
            };
        if (!showPresence || id == Guid.Empty || size < 20) return holder;

        var badgeSize = size >= 36 ? 13 : 10;
        var badge = new Border
        {
            Width = badgeSize, Height = badgeSize, CornerRadius = new CornerRadius(badgeSize / 2),
            VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Right,
            IsHitTestVisible = false,
        };
        var avatar = new Border
        {
            Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left,
            Child = new Grid { Children = { holder, badge } }
        };
        TrackPresence(badge, id);
        return avatar;
    }

    private async Task OpenPersonCard(string name, Guid id, Guid? version, MemberInfo? known = null)
    {
        known ??= conversationMembers.FirstOrDefault(member => member.UserId == id);
        var identity = Column(UserAvatar(name, id, version, 72, interactive: false), Text(name, 19, strong: true));
        if (known is { UserName.Length: > 0 })
            identity.Children.Add(Text("@" + known.UserName, 13, "muted"));
        if (known is not null)
            foreach (var role in known.Roles)
                identity.Children.Add(RoleLabelText(role.Name, role.Color));
        if (client is { } source && id != profile?.Id)
            identity.Children.Add(IconButton("ChatBubbleOutlineOutlined", "Написать", () => Run(() => WriteToMember(source, id))));
        var presence = knownPresence.GetValueOrDefault(id);
        if (client is { } active)
        {
            try
            {
                presence = (await active.Post<UserPresenceInfo[]>("api/presence", new[] { id })).FirstOrDefault();
            }
            catch (HttpRequestException) { }
            if (client != active) return;
        }
        identity.Children.Insert(2, Text(PresenceLabel(presence), 13, "secondary"));
        await ShowDialog("Профиль", identity, 360);
    }

    private async Task SetPortrait(Border holder, MessengerClient source, Guid id, Guid version, bool space = false)
    {
        var key = (id, version);
        var cache = space ? spaceAvatarImages : avatarImages;
        if (!cache.TryGetValue(key, out var load))
        {
            if (cache.Count >= 180) cache.Clear();
            cache[key] = load = LoadPortrait(source, id, version, space);
        }
        if (await load is { } image && client == source)
        {
            holder.ClipToBounds = true;
            holder.Background = new ImageBrush { Source = image, Stretch = Stretch.UniformToFill };
            holder.Child = null;
        }
    }

    internal static async Task<Bitmap?> LoadPortrait(MessengerClient source, Guid id, Guid version, bool space = false)
    {
        try
        {
            using var stream = new MemoryStream(await source.Download($"api/avatars/{(space ? "space/" : "")}{id}/{version}"));
            return new Bitmap(stream);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private Task ShowAvatarSettings()
    {
        var actions = Column(IconButton("PhotoLibraryOutlined", "Выбрать изображение", () => Run(() => SetAvatar())));
        if (profile?.AvatarVersion is not null)
        {
            var remove = IconButton("DeleteOutlineOutlined", "Удалить аватар", () => Run(RemoveAvatar));
            remove.Classes.Add("danger");
            actions.Children.Add(remove);
        }
        return ShowDialog("Аватар", actions);
    }

    private async Task SetAvatar(Guid? spaceId = null)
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
        await source.Upload<System.Text.Json.JsonElement>(spaceId is { } id ? $"api/avatars/space/{id}" : "api/avatars/me", png, "avatar.png");
        if (spaceId is not null)
        {
            await RefreshWorkspace();
            await ShowSpace();
            return;
        }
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
