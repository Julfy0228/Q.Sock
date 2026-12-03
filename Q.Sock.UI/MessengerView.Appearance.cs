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
        var page = Column(Text("Режим оформления"), picker, ThemeSlot(false), ThemeSlot(true),
            IconButton("ShareOutlined", "Поделиться темой", () => Run(ShowThemeQr)),
            Button("Импорт темы из JSON", () => Run(ImportTheme)),
            Button("Импорт QR-кода из изображения", () => Run(ImportQrTheme)),
            Button("Экспорт темы в JSON", () => Run(() => ExportTheme(false))));
        if (qrScanner is not null)
            page.Children.Add(Button("Сканировать QR-код камерой", () => Run(ScanTheme)));
        return ShowDialog("Оформление", page, activity: true);
    }

    private sealed record ThemeChoice(Guid? Id, string Name)
    {
        public override string ToString() => Name;
    }

    private Control ThemeSlot(bool dark)
    {
        var builtin = new ThemeChoice(null, dark ? "Стандартная тёмная" : "Стандартная светлая");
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
        return Column(Text(label, 14, strong: true), picker,
            Button("Изменить и сохранить копию", () => Run(() => EditThemeCopy(dark))));
    }

    private Task EditThemeCopy(bool dark)
    {
        var theme = SelectedTheme(dark);
        var copy = new MessengerTheme
        {
            Name = theme.Name[..Math.Min(theme.Name.Length, 52)] + " (копия)",
            Colors = new(theme.Colors),
        };
        var model = new AppearanceViewModel(
            copy,
            proposed => Run(async () =>
            {
                await SaveThemeCopy(dark, proposed);
                await ShowThemeEditor();
            }),
            ShowThemeEditor
        );
        return ShowDialog("Копия темы", new AppearanceView { DataContext = model }, activity: true);
    }

    private async Task SaveThemeCopy(bool dark, MessengerTheme proposed)
    {
        var theme = MessengerTheme.Parse(proposed.Export());
        var id = Guid.NewGuid();
        appearance.Themes.Add(id, theme);
        await SelectTheme(dark, id);
    }
}
