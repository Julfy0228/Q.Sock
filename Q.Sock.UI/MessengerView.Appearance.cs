using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Q.Sock.Core;
using Q.Sock.UI.ViewModels;
using Q.Sock.UI.Views;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private const string AppearancePreferenceKey = "appearance";
    private AppearancePreferences appearance = new();
    private Application? appearanceApplication;

    private enum AppearanceMode { System, Light, Dark }

    private sealed class AppearancePreferences
    {
        public AppearancePreferences() { }
        public AppearanceMode Mode { get; set; }
        public Guid? LightTheme { get; set; }
        public Guid? DarkTheme { get; set; }
        public Dictionary<Guid, MessengerTheme> Themes { get; set; } = [];
    }

    private bool IsDarkAppearance => appearance.Mode switch
    {
        AppearanceMode.Dark => true,
        AppearanceMode.Light => false,
        _ => (appearanceApplication?.ActualThemeVariant ?? ActualThemeVariant) == ThemeVariant.Dark,
    };

    private void AttachAppearance()
    {
        if (appearanceApplication is null && Application.Current is { } app)
        {
            appearanceApplication = app;
            app.ActualThemeVariantChanged += SystemAppearanceChanged;
        }
        ApplyAppearance();
    }

    private void DetachAppearance()
    {
        if (appearanceApplication is { } app)
            app.ActualThemeVariantChanged -= SystemAppearanceChanged;
        appearanceApplication = null;
    }

    private void SystemAppearanceChanged(object? sender, EventArgs args) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (appearanceApplication is not null && appearance.Mode == AppearanceMode.System)
                ApplyCurrentPalette();
        });

    private async Task LoadAppearance()
    {
        try
        {
            if (await preferences.Read(AppearancePreferenceKey) is { } saved)
            {
                var loaded = JsonSerializer.Deserialize<AppearancePreferences>(saved);
                if (loaded is not null && Enum.IsDefined(loaded.Mode) && loaded.Themes is not null)
                {
                    // Skip damaged copies without dropping the other saved themes.
                    foreach (var (id, theme) in loaded.Themes.ToArray())
                        if (!IsUsableTheme(theme))
                            loaded.Themes.Remove(id);
                    appearance = loaded;
                }
            }
            else if (await preferences.Read("theme") is { } old)
            {
                var theme = MessengerTheme.Parse(old);
                var standard = MessengerTheme.Standard(dark: true);
                var unchangedDefault = theme.Name == "Мессенджер" && standard.Colors.All(
                    color => string.Equals(theme.Colors.GetValueOrDefault(color.Key), color.Value,
                        StringComparison.OrdinalIgnoreCase));
                if (!unchangedDefault && !MessengerStyles.IsPreviousDefault(theme))
                {
                    var id = Guid.NewGuid();
                    appearance.Themes[id] = theme;
                    appearance.DarkTheme = id;
                }
                await SaveAppearance();
            }
        }
        catch (Exception error) when (error is JsonException or ArgumentException)
        {
            ClientDiagnostics.Record("Appearance preferences", error);
        }
        ApplyAppearance();
    }

    private static bool IsUsableTheme(MessengerTheme? theme)
    {
        if (theme is null)
            return false;
        try { _ = MessengerTheme.Parse(theme.Export()); return true; }
        catch (ArgumentException) { return false; }
    }

    private Task SaveAppearance() =>
        preferences.Write(AppearancePreferenceKey, JsonSerializer.Serialize(appearance));

    private void ApplyAppearance()
    {
        if (appearanceApplication is { } app)
            app.RequestedThemeVariant = appearance.Mode switch
            {
                AppearanceMode.Light => ThemeVariant.Light,
                AppearanceMode.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        ApplyCurrentPalette();
    }

    private void ApplyCurrentPalette()
    {
        var dark = IsDarkAppearance;
        currentTheme = SelectedTheme(dark);
        ApplyTheme();
    }

    private MessengerTheme SelectedTheme(bool dark) =>
        (dark ? appearance.DarkTheme : appearance.LightTheme) is { } id
            && appearance.Themes.TryGetValue(id, out var saved) ? saved : MessengerTheme.Standard(dark);

    private async Task SelectTheme(bool dark, Guid? id)
    {
        if (dark) appearance.DarkTheme = id;
        else appearance.LightTheme = id;
        ApplyCurrentPalette();
        await SaveAppearance();
    }

    private async Task ImportQrTheme()
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(
            new()
            {
                Title = "Изображение с QR-кодом темы",
                AllowMultiple = false,
                FileTypeFilter = [Avalonia.Platform.Storage.FilePickerFileTypes.ImageAll],
            }
        );
        if (files.Count == 0)
            return;
        await using var source = await files[0].OpenReadAsync();
        using var image = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            if (image.Length + read > 10 * 1024 * 1024)
                throw new InvalidDataException("Изображение должно быть меньше 10 МБ.");
            await image.WriteAsync(buffer.AsMemory(0, read));
        }
        image.Position = 0;
        await ApplyImportedTheme(QrCodeReader.Decode(image));
    }

    private async Task ScanTheme()
    {
        if (await qrScanner!.Scan() is { } json)
            await ApplyImportedTheme(json);
    }

    private async Task ApplyImportedTheme(string json)
    {
        var theme = MessengerTheme.Parse(json);
        await SaveThemeCopy(IsDarkAppearance, theme);
        await ShowThemeEditor();
    }

    private void ConfigureThemeStyles() => Styles.Add(new MessengerStyles());

    private async Task ShowThemeQr()
    {
        var png = currentTheme.QrPng();
        using var source = new MemoryStream(png);
        var bitmap = new Bitmap(source);
        var size = Math.Clamp(Math.Min(ContentViewport.Width - 80, ContentViewport.Height - 150), 96, 320);
        var preview = new Image { Source = bitmap, Width = size, Height = size };
        await ShowDialog("QR-код темы", Column(preview, Primary("Сохранить в файл", () => Run(() => SaveThemeFile("qsock-theme.png", png)))), 400);
        var brightness = displaySettings?.MaximizeBrightness();
        dialogClosed = () =>
        {
            brightness?.Dispose();
            bitmap.Dispose();
        };
    }

    private Task ShowThemeEditor()
    {
        var system = new Choice(nameof(AppearanceMode.System), "Как в системе");
        Choice[] modes = [system, new(nameof(AppearanceMode.Light), "Светлый"), new(nameof(AppearanceMode.Dark), "Тёмный")];
        var picker = new ComboBox
        {
            ItemsSource = modes,
            SelectedItem = modes.FirstOrDefault(mode => mode.Value == appearance.Mode.ToString()) ?? system,
        };
        Avalonia.Automation.AutomationProperties.SetName(picker, "Режим оформления");
        picker.SelectionChanged += async (_, _) =>
        {
            if (picker.SelectedItem is Choice choice && Enum.TryParse<AppearanceMode>(choice.Value, out var mode))
            {
                appearance.Mode = mode;
                ApplyAppearance();
                await Run(SaveAppearance);
            }
        };
        var page = Column(Field("Режим оформления", picker), ThemeSlot(false), ThemeSlot(true),
            IconButton("PaletteOutlined", "Все темы", () => Run(ShowThemeLibrary)),
            IconButton("ShareOutlined", "Поделиться темой", () => Run(ShowThemeQr)),
            IconButton("FileUploadOutlined", "Импорт темы из JSON", () => Run(ImportTheme)),
            IconButton("ImageOutlined", "Импорт QR-кода из изображения", () => Run(ImportQrTheme)),
            IconButton("FileDownloadOutlined", "Экспорт темы в JSON", () => Run(() => ExportTheme(false))));
        if (qrScanner is not null)
            page.Children.Add(IconButton("QrCodeScanner", "Сканировать QR-код камерой", () => Run(ScanTheme)));
        return ShowDialog("Оформление", page, activity: true);
    }

    private sealed record ThemeChoice(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private Control ThemeSlot(bool dark)
    {
        var builtin = new ThemeChoice(null, MessengerTheme.Standard(dark).Name);
        var choices = new[] { builtin }.Concat(appearance.Themes.Select(entry => new ThemeChoice(entry.Key, entry.Value.Name))
            .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)).ToArray();
        var selected = dark ? appearance.DarkTheme : appearance.LightTheme;
        var picker = new ComboBox
        {
            ItemsSource = choices,
            SelectedItem = choices.FirstOrDefault(option => option.Id == selected) ?? builtin,
        };
        var label = dark ? "Тема для тёмного режима" : "Тема для светлого режима";
        Avalonia.Automation.AutomationProperties.SetName(picker, label);
        picker.SelectionChanged += async (_, _) =>
        {
            if (picker.SelectedItem is ThemeChoice choice)
                await Run(() => SelectTheme(dark, choice.Id));
        };
        return Field(label, picker);
    }

    private Task ShowThemeLibrary()
    {
        var list = Column(IconButton("Add", "Создать тему", () => Run(() => EditLibraryTheme(
            new MessengerTheme { Name = "Новая тема", Colors = new(currentTheme.Colors) }))));
        list.Children.Add(Text("Встроенные", 15, strong: true));
        foreach (var dark in new[] { false, true })
        {
            var standard = MessengerTheme.Standard(dark);
            list.Children.Add(ThemeLibraryRow(standard,
                IconButton("ContentCopy", "Создать копию", () => Run(() => EditLibraryTheme(
                    new MessengerTheme { Name = standard.Name + " (копия)", Colors = new(standard.Colors) })), compact: true)));
        }
        list.Children.Add(Text("Мои темы", 15, strong: true));
        if (appearance.Themes.Count == 0)
            list.Children.Add(Text("Здесь появятся созданные и импортированные темы.", 13, "muted"));
        foreach (var (id, theme) in appearance.Themes.OrderBy(entry => entry.Value.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var delete = IconButton("DeleteOutlineOutlined", "Удалить", () => Run(() => ConfirmDeleteTheme(id, theme)), compact: true);
            delete.Classes.Add("danger");
            delete.Content = new MaterialIcon("DeleteOutlineOutlined", 20) { Foreground = Avalonia.Media.Brushes.White };
            list.Children.Add(ThemeLibraryRow(theme,
                IconButton("EditOutlined", "Редактировать", () => Run(() => EditLibraryTheme(theme, id)), compact: true),
                delete));
        }
        list.Children.Add(IconButton("ArrowBack", "К оформлению", () => Run(ShowThemeEditor)));
        return ShowDialog("Все темы", list, activity: true);
    }

    private static Control ThemeLibraryRow(MessengerTheme theme, params Control[] actions)
    {
        var name = Ellipsis(theme.Name, 14, strong: true);
        name.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        row.Children.Add(name);
        var tools = Row(actions);
        tools.Spacing = 4;
        Grid.SetColumn(tools, 1);
        row.Children.Add(tools);
        return row;
    }

    private Task EditLibraryTheme(MessengerTheme theme, Guid? id = null)
    {
        var model = new AppearanceViewModel(
            theme,
            proposed => Run(async () =>
            {
                appearance.Themes[id ?? Guid.NewGuid()] = MessengerTheme.Parse(proposed.Export());
                ApplyCurrentPalette();
                await SaveAppearance();
                await ShowThemeLibrary();
            }),
            ShowThemeLibrary)
        {
            SaveLabel = "Сохранить",
        };
        return ShowDialog(id is null ? "Новая тема" : "Редактирование темы",
            new AppearanceView { DataContext = model }, activity: true);
    }

    private Task ConfirmDeleteTheme(Guid id, MessengerTheme theme) => ShowDialog("Удаление темы", Column(
        Text($"Удалить тему «{theme.Name}»?"),
        Danger("Удалить", () => Run(async () =>
        {
            if (appearance.Themes.Remove(id))
            {
                if (appearance.LightTheme == id) appearance.LightTheme = null;
                if (appearance.DarkTheme == id) appearance.DarkTheme = null;
                ApplyCurrentPalette();
                await SaveAppearance();
            }
            await ShowThemeLibrary();
        })),
        Button("Отмена", ShowThemeLibrary)));

    private async Task SaveThemeCopy(bool dark, MessengerTheme proposed)
    {
        var theme = MessengerTheme.Parse(proposed.Export());
        var id = Guid.NewGuid();
        appearance.Themes.Add(id, theme);
        await SelectTheme(dark, id);
    }
}
