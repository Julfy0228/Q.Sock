using System.Collections.ObjectModel;
using Q.Sock.Core;

namespace Q.Sock.UI.ViewModels;

public sealed class AppearanceViewModel : ViewModel
{
    private string name;
    private string? nameError;

    public AppearanceViewModel(
        MessengerTheme theme,
        Func<MessengerTheme, Task> apply,
        Func<Task> cancel
    )
    {
        name = theme.Name;
        foreach (
            var (key, label) in new[]
            {
                ("background", "Фон"),
                ("panel", "Панели"),
                ("surface", "Поля и кнопки"),
                ("text", "Основной текст"),
                ("muted", "Второстепенный текст"),
                ("accent", "Акцент"),
            }
        )
            Colors.Add(new ThemeColorItem(key, label, theme.Colors[key]));
        ApplyCommand = new(() =>
        {
            var title = Name.Trim();
            if (title.Length is < 1 or > 60)
            {
                NameError = "Введите название темы до 60 символов.";
                return Task.CompletedTask;
            }
            return apply(
                new MessengerTheme
                {
                    Name = title,
                    Colors = Colors.ToDictionary(item => item.Key, item => item.Value.Trim()),
                }
            );
        });
        CancelCommand = new(cancel);
    }

    public string Name
    {
        get => name;
        set
        {
            Set(ref name, value ?? "");
            NameError = null;
        }
    }
    public string? NameError
    {
        get => nameError;
        private set
        {
            Set(ref nameError, value);
            Notify(nameof(ShowNameError));
        }
    }
    public bool ShowNameError => NameError is not null;
    public string SaveLabel { get; init; } = "Сохранить копию";
    public ObservableCollection<ThemeColorItem> Colors { get; } = [];
    public AsyncCommand ApplyCommand { get; }
    public AsyncCommand CancelCommand { get; }
}

public sealed class ThemeColorItem(string key, string label, string value) : ViewModel
{
    private Avalonia.Media.Color color = Avalonia.Media.Color.Parse(value);
    public string Key { get; } = key;
    public string Label { get; } = label;
    private bool expanded;

    public string Value => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    public Avalonia.Media.IBrush Swatch => new Avalonia.Media.SolidColorBrush(color);
    public bool Expanded
    {
        get => expanded;
        set => Set(ref expanded, value);
    }
    public Avalonia.Media.Color SelectedColor
    {
        get => color;
        set
        {
            if (Set(ref color, value))
            {
                Notify(nameof(Value));
                Notify(nameof(Swatch));
            }
        }
    }
}
