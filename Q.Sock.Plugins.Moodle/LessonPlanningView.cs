using System.Globalization;
using System.Net.Mail;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.TextInput;
using Avalonia.Layout;
using Avalonia.Media;
using Q.Sock.Shared.Models;
using Q.Sock.UI;
using Q.Sock.UI.Plugins;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.Plugins.Moodle;

public sealed class LessonPlanningView : UserControl
{
    private readonly ClientPluginContext context;
    private readonly TextBox title = Input("Например, разбор лабораторной");
    private readonly CalendarDatePicker date = new()
    {
        SelectedDate = DateTime.Today.AddDays(1),
        DisplayDateStart = DateTime.Today,
        FirstDayOfWeek = DayOfWeek.Monday,
        SelectedDateFormat = CalendarDatePickerFormat.Custom,
        CustomDateFormatString = "dd.MM.yyyy",
    };
    private readonly TextBox time = Input("ЧЧ:ММ", "10:00");
    private readonly ComboBox repeat = new()
    {
        ItemsSource = new[] { "Без повторов", "По числителю", "По знаменателю" },
        SelectedIndex = 0,
    };
    private readonly CalendarDatePicker firstNumerator = new() { FirstDayOfWeek = DayOfWeek.Monday };
    private readonly CalendarDatePicker repeatUntil = new() { FirstDayOfWeek = DayOfWeek.Monday };
    private readonly ComboBox duration = new() { MaxDropDownHeight = 240 };
    private readonly TextBox email = Input("name@example.org");
    private readonly ToggleSwitch reminder = new()
    {
        IsChecked = true,
        OnContent = null,
        OffContent = null,
        VerticalAlignment = VerticalAlignment.Center,
    };
    private readonly Button courseButton = new() { IsEnabled = false };
    private readonly TextBlock courseCaption = Ellipsis("Загрузка…", 14, "secondary");
    private readonly TextBox courseSearch = Input("Найти курс");
    private readonly StackPanel courseOptions = new() { Spacing = 4 };
    private readonly Flyout coursePicker = new() { Placement = PlacementMode.BottomEdgeAlignedLeft };
    private MoodleCourse[] courses = [];
    private MoodleCourse? selectedCourse;

    private readonly TextBox materialUrl = Input("https://example.org/material");
    private readonly TextBlock materialCaption = Ellipsis("", 13);
    private readonly TextBlock materialPage = Text("", 12, "muted");
    private readonly TextBlock emptyMaterials = Text("Материалы пока не добавлены", 13, "muted");
    private readonly TextBlock materialError = Text("", 12, "dangerText");
    private readonly List<Uri> materials = [];
    private readonly Grid materialNavigation = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
    private readonly WrapPanel materialActions = new() { ItemSpacing = 8, LineSpacing = 8 };
    private int materialIndex;

    private readonly TextBlock result = new()
    {
        Classes = { "form-message" },
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
    };
    private readonly Button save;
    private bool loadingCourses;
    private bool saving;
    private DateTime? suggestedNumerator;

    public LessonPlanningView(ClientPluginContext context)
    {
        this.context = context;
        save = Primary("Запланировать", Save);
        save.IsEnabled = false;

        var details = Card(BuildDetails());
        var materialCard = Card(BuildMaterials());
        var sections = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,0"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 16,
        };
        details.VerticalAlignment = VerticalAlignment.Top;
        materialCard.VerticalAlignment = VerticalAlignment.Top;
        sections.Children.Add(details);
        sections.Children.Add(materialCard);
        Grid.SetRow(materialCard, 1);

        result.IsVisible = false;
        Content = Column(sections, result, save);
        SizeChanged += (_, _) =>
        {
            var wide = Bounds.Width >= 700;
            sections.ColumnDefinitions[1].Width = wide ? GridLength.Star : new GridLength(0);
            sections.ColumnSpacing = wide ? 16 : 0;
            sections.RowSpacing = wide ? 0 : 16;
            Grid.SetColumn(materialCard, wide ? 1 : 0);
            Grid.SetRow(materialCard, wide ? 0 : 1);
            save.HorizontalAlignment = Bounds.Width < 420 ? HorizontalAlignment.Stretch : HorizontalAlignment.Right;
        };
        AttachedToVisualTree += async (_, _) => await LoadCourses();
    }

    private StackPanel BuildDetails()
    {
        courseButton.Classes.Add("picker");
        courseButton.Content = SideBySide(courseCaption, new MaterialIcon("ExpandMore", 20), "*,Auto");
        var options = Column(courseSearch, new ScrollViewer
        {
            Content = courseOptions,
            MaxHeight = 230,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        coursePicker.Content = options;
        coursePicker.FlyoutPresenterClasses.Add("course-picker");
        coursePicker.Opening += (_, _) =>
        {
            options.Width = Math.Clamp(courseButton.Bounds.Width - 24, 120, 420);
            courseSearch.Text = "";
            FilterCourses();
        };
        courseButton.Flyout = coursePicker;
        courseSearch.TextChanged += (_, _) => FilterCourses();

        title.MaxLength = 100;
        time.MaxLength = 5;
        time.LostFocus += (_, _) =>
        {
            if (TryReadTime(out var value))
                time.Text = value.ToString("HH:mm", CultureInfo.InvariantCulture);
        };
        TextInputOptions.SetContentType(email, TextInputContentType.Email);
        duration.ItemsSource = Enumerable.Range(1, 16).Select(step => $"{step * 15} мин").ToArray();
        duration.SelectedIndex = 5;

        const string reminderLabel = "Напомнить участникам";
        AutomationProperties.SetName(reminder, reminderLabel);
        var reminderText = Text(reminderLabel);
        reminderText.VerticalAlignment = VerticalAlignment.Center;
        date.PropertyChanged += (_, change) =>
        {
            if (change.Property == CalendarDatePicker.SelectedDateProperty)
                SuggestNumeratorDate();
        };
        SuggestNumeratorDate();
        var repeatDetails = Column(
            Field("Дата в первой неделе числителя", firstNumerator),
            Text("Сверьте предложенную дату с учебным календарём курса.", 12, "muted"),
            Field("Повторять до", repeatUntil)
        );
        repeatDetails.IsVisible = false;
        repeat.SelectionChanged += (_, _) => repeatDetails.IsVisible = repeat.SelectedIndex > 0;

        return Column(
            Text("О занятии", 17, strong: true),
            Field("Название занятия", title),
            Field("Курс Moodle", courseButton),
            SideBySide(Field("Дата", date), Field("Начало", time), "*,94"),
            Field("Длительность", duration),
            Field("Повтор", repeat),
            repeatDetails,
            Field("Почта для связи (необязательно)", email),
            SideBySide(reminderText, reminder, "*,Auto")
        );
    }

    private void SuggestNumeratorDate()
    {
        if (date.SelectedDate is not { } lessonDate ||
            (firstNumerator.SelectedDate is { } chosen && chosen.Date != suggestedNumerator))
            return;

        var september = new DateTime(lessonDate.Year - (lessonDate.Month < 9 ? 1 : 0), 9, 1);
        suggestedNumerator = september.DayOfWeek switch
        {
            DayOfWeek.Saturday => september.AddDays(2),
            DayOfWeek.Sunday => september.AddDays(1),
            _ => september,
        };
        firstNumerator.SelectedDate = suggestedNumerator;
    }

    private StackPanel BuildMaterials()
    {
        var previous = IconButton("ChevronLeft", "Предыдущий материал", () => SelectMaterial(-1), compact: true);
        var next = IconButton("ChevronRight", "Следующий материал", () => SelectMaterial(1), compact: true);
        materialPage.HorizontalAlignment = HorizontalAlignment.Center;
        materialPage.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(materialPage, 1);
        Grid.SetColumn(next, 2);
        materialNavigation.Children.Add(previous);
        materialNavigation.Children.Add(materialPage);
        materialNavigation.Children.Add(next);

        materialActions.Children.Add(Button("Открыть", OpenMaterial));
        materialActions.Children.Add(Danger("Удалить", RemoveMaterial));
        var add = IconButton("Add", "Добавить материал", AddMaterial);
        add.IsEnabled = false;
        materialUrl.TextChanged += (_, _) =>
        {
            add.IsEnabled = !string.IsNullOrWhiteSpace(materialUrl.Text);
            ShowMaterialError("");
        };

        UpdateMaterialCard();
        return Column(
            Text("Материалы занятия", 17, strong: true),
            emptyMaterials,
            materialCaption,
            materialNavigation,
            materialActions,
            Field("Ссылка на материал", materialUrl),
            materialError,
            add
        );
    }

    private static Grid SideBySide(Control left, Control right, string widths)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions(widths), ColumnSpacing = 8 };
        Grid.SetColumn(right, 1);
        row.Children.Add(left);
        row.Children.Add(right);
        return row;
    }

    private async Task LoadCourses()
    {
        if (loadingCourses || courses.Length > 0)
            return;
        loadingCourses = true;
        try
        {
            courses = await context.Client.Get<MoodleCourse[]>("api/modules/moodle/courses");
            var initial = courses.FirstOrDefault(item => item.ChatId == context.ChatId || item.RoomId == context.ChatId)
                ?? courses.FirstOrDefault();
            if (initial is null)
            {
                courseCaption.Text = "Нет доступных курсов";
                return;
            }
            courseButton.IsEnabled = true;
            SetCourse(initial);
        }
        catch (Exception exception)
        {
            courseCaption.Text = "Не удалось загрузить курсы";
            ShowResult(exception.Message, isError: true);
        }
        finally
        {
            loadingCourses = false;
        }
    }

    private void FilterCourses()
    {
        var query = courseSearch.Text?.Trim() ?? "";
        courseOptions.Children.Clear();
        foreach (var item in courses.Where(item => item.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
        {
            var option = Button(item.Name, () =>
            {
                SetCourse(item);
                coursePicker.Hide();
                return Task.CompletedTask;
            });
            option.Content = Text(item.Name, 13);
            option.HorizontalAlignment = HorizontalAlignment.Stretch;
            option.HorizontalContentAlignment = HorizontalAlignment.Left;
            if (item == selectedCourse)
                option.Classes.Add("selected");
            courseOptions.Children.Add(option);
        }
        if (courseOptions.Children.Count == 0)
            courseOptions.Children.Add(Text("Курсы не найдены", 13, "muted"));
    }

    private void SetCourse(MoodleCourse item)
    {
        selectedCourse = item;
        courseCaption.Text = item.Name;
        ToolTip.SetTip(courseButton, item.Name);
        save.IsEnabled = !saving;
    }

    private Task AddMaterial()
    {
        if (!Uri.TryCreate(materialUrl.Text?.Trim(), UriKind.Absolute, out var address)
            || address.Scheme is not ("https" or "http"))
        {
            ShowMaterialError("Укажите ссылку HTTP или HTTPS.");
            return Task.CompletedTask;
        }
        if (materials.Count >= 20)
        {
            ShowMaterialError("Можно добавить до 20 материалов.");
            return Task.CompletedTask;
        }
        materials.Add(address);
        materialIndex = materials.Count - 1;
        materialUrl.Text = "";
        UpdateMaterialCard();
        return Task.CompletedTask;
    }

    private Task SelectMaterial(int offset)
    {
        if (materials.Count > 0)
        {
            materialIndex = (materialIndex + offset + materials.Count) % materials.Count;
            UpdateMaterialCard();
        }
        return Task.CompletedTask;
    }

    private async Task OpenMaterial()
    {
        if (materials.Count == 0 || TopLevel.GetTopLevel(this) is not { } top)
            return;
        if (!await top.Launcher.LaunchUriAsync(materials[materialIndex]))
            ShowMaterialError("Не удалось открыть ссылку.");
    }

    private Task RemoveMaterial()
    {
        if (materials.Count > 0)
        {
            materials.RemoveAt(materialIndex);
            materialIndex = Math.Clamp(materialIndex, 0, Math.Max(0, materials.Count - 1));
            ShowMaterialError("");
            UpdateMaterialCard();
        }
        return Task.CompletedTask;
    }

    private void UpdateMaterialCard()
    {
        var hasMaterial = materials.Count > 0;
        materialCaption.IsVisible = hasMaterial;
        materialActions.IsVisible = hasMaterial;
        materialNavigation.IsVisible = materials.Count > 1;
        emptyMaterials.IsVisible = !hasMaterial;
        materialCaption.Text = hasMaterial ? materials[materialIndex].AbsoluteUri : "";
        ToolTip.SetTip(materialCaption, materialCaption.Text);
        materialPage.Text = $"{materialIndex + 1} из {materials.Count}";
    }

    private void ShowMaterialError(string message)
    {
        materialError.Text = message;
        materialError.IsVisible = message.Length > 0;
    }

    private bool TryReadTime(out TimeOnly value) => TimeOnly.TryParseExact(
        time.Text?.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out value
    );

    private void ShowResult(string message, bool isError = false)
    {
        result.Classes.Set("error", isError);
        result.Text = message;
        result.IsVisible = message.Length > 0;
    }

    private async Task Save()
    {
        if (saving || selectedCourse is not { } course)
            return;
        var lessonTitle = title.Text?.Trim();
        if (string.IsNullOrEmpty(lessonTitle))
        {
            ShowResult("Введите название занятия.", isError: true);
            title.Focus();
            return;
        }
        if (date.SelectedDate is not { } day)
        {
            ShowResult("Укажите дату занятия.", isError: true);
            return;
        }
        if (!TryReadTime(out var start))
        {
            ShowResult("Введите время в формате ЧЧ:ММ, например 09:30.", isError: true);
            time.Focus();
            return;
        }
        var localDate = DateTime.SpecifyKind(day.Date + start.ToTimeSpan(), DateTimeKind.Local);
        DateTime[] additional = [];
        if (repeat.SelectedIndex > 0)
        {
            if (firstNumerator.SelectedDate is not { } anchor || repeatUntil.SelectedDate is not { } until ||
                Monday(anchor) > Monday(day) || until.Date < day.Date || (until.Date - day.Date).TotalDays > 364)
            {
                ShowResult("Укажите первую неделю числителя и дату окончания серии в пределах года.", isError: true);
                return;
            }
            static DateTime Monday(DateTime date) => date.Date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
            var parity = (int)((Monday(day) - Monday(anchor)).TotalDays / 7) % 2;
            if (parity != repeat.SelectedIndex - 1)
                localDate = localDate.AddDays(7);
            if (localDate.Date > until.Date)
            {
                ShowResult("До выбранной даты нет занятий с такой периодичностью.", isError: true);
                return;
            }
            additional = Enumerable.Range(1, (int)((until.Date - localDate.Date).TotalDays / 14))
                .Select(index => localDate.AddDays(index * 14).ToUniversalTime()).ToArray();
        }
        var startsAtUtc = localDate.ToUniversalTime();
        if (startsAtUtc < DateTime.UtcNow)
        {
            ShowResult("Выберите время в будущем.", isError: true);
            return;
        }
        var contact = email.Text?.Trim();
        if (!string.IsNullOrEmpty(contact) && !MailAddress.TryCreate(contact, out _))
        {
            ShowResult("Проверьте адрес электронной почты.", isError: true);
            email.Focus();
            return;
        }

        saving = true;
        save.IsEnabled = false;
        ShowResult("");
        try
        {
            await context.Client.Post<CallInfo>(
                "api/modules/moodle/lessons",
                new LessonRequest
                {
                    ChatId = course.RoomId,
                    Title = lessonTitle,
                    StartsAtUtc = startsAtUtc,
                    AdditionalStartsAtUtc = additional,
                    DurationMinutes = (duration.SelectedIndex + 1) * 15,
                    ContactEmail = contact,
                    Reminder = reminder.IsChecked == true,
                    Materials = materials.Select(item => item.AbsoluteUri).ToArray(),
                }
            );
            ShowResult(additional.Length == 0 ? "Занятие запланировано. Оно появится в календаре Moodle."
                : $"Запланировано занятий — {additional.Length + 1}. Они появятся в календаре Moodle.");
            context.ShowMessage("Занятие запланировано");
            context.RefreshWorkspace();
        }
        catch (Exception exception)
        {
            ShowResult(exception.Message, isError: true);
        }
        finally
        {
            saving = false;
            save.IsEnabled = true;
        }
    }
}

public sealed class MoodleCourse
{
    public Guid Id { get; set; }
    public Guid ChatId { get; set; }
    public Guid RoomId { get; set; }
    public string Name { get; set; } = "";

    public override string ToString() => Name;
}
