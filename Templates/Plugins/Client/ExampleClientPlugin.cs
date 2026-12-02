using Avalonia.Controls;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Templates.Plugins.Client;

public sealed class ExampleClientPlugin : ClientPlugin
{
    // ID должен быть постоянным. Для нового выпуска меняйте Version.
    public override string Id => "example-client";
    public override string Version => "1.0.0";
    public override string Title => "Пример модуля";

    // Q.Sock вызывает этот метод, когда пользователь открывает модуль.
    public override Control CreateView(ClientPluginContext context) =>
        new TextBlock { Text = $"Подключено к {context.Client.Server.Host}." };

    // GetActions добавляет кнопку в боковую панель. Execute срабатывает при нажатии.
    public override IReadOnlyList<ClientUiAction> GetActions(ClientPluginContext context) =>
    [
        new()
        {
            Id = $"{Id}.open",
            Title = Title,
            Location = ClientUiLocation.Sidebar,
            Execute = () => context.OpenDialog(Title, CreateView(context), 420),
        },
    ];
}
