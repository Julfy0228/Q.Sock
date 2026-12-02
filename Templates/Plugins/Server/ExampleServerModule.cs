using Microsoft.AspNetCore.Builder;
using Q.Sock.Server.Modules;

namespace Q.Sock.Templates.Plugins.Server;

public sealed class ExampleServerModule : ServerModule
{
    // Укажите уникальный ID. Для нового выпуска меняйте Version.
    public override string Id => "example-server";
    public override string Version => "1.0.0";

    // Q.Sock вызывает этот метод для регистрации HTTP-маршрутов модуля.
    public override void MapEndpoints(WebApplication app)
    {
        app.MapGet($"/api/modules/{Id}/ping", () => new { Id, Version })
            .RequireAuthorization();
    }
}
