using Avalonia.Controls;
using Avalonia.Input.TextInput;
using static Q.Sock.UI.UiFactory;

namespace Q.Sock.UI;

public sealed partial class MessengerView
{
    private Task ShowTwoFactorPreview()
    {
        Choice[] methods =
        [
            new("email", "Электронная почта"),
            new("sms", "SMS"),
            new("app", "Приложение-аутентификатор"),
        ];
        var method = new ComboBox
        {
            ItemsSource = methods,
            SelectedIndex = 0,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
        };
        var destination = Input("name@example.com");
        var address = Field("Электронная почта", destination);
        var instruction = Text("Введите адрес, на который будет приходить код.", 13, "muted");
        var code = Input("6 цифр");
        code.MaxLength = 6;
        TextInputOptions.SetContentType(code, TextInputContentType.Digits);
        method.SelectionChanged += (_, _) =>
        {
            var selection = (method.SelectedItem as Choice)?.Value;
            address.IsVisible = selection != "app";
            var phone = selection == "sms";
            ((TextBlock)address.Children[0]).Text = phone ? "Номер телефона" : "Электронная почта";
            destination.PlaceholderText = phone ? "+7…" : "name@example.com";
            destination.Text = "";
            code.Text = "";
            instruction.Text = selection switch
            {
                "sms" => "Введите номер в международном формате.",
                "app" => "Откройте приложение-аутентификатор и введите текущий код.",
                _ => "Введите адрес, на который будет приходить код.",
            };
        };
        var enable = Primary("Включить двухфакторную защиту", () => Task.CompletedTask);
        enable.IsEnabled = false;
        return ShowDialog("Двухфакторная аутентификация", Column(
            Text("Предпросмотр. Подключение защиты и проверка кодов пока недоступны.", 13, "muted"),
            Field("Способ подтверждения", method), address, instruction,
            Field("Код подтверждения", code), enable), 440);
    }
}
