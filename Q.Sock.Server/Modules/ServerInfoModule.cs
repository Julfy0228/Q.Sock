using Q.Sock.Shared.Models.Modules;

namespace Q.Sock.Server.Modules;

public sealed class ServerInfoModule : ServerModule
{
    public override ModuleManifest Manifest { get; } = new("server-info", "О сервере", 1,
        [new ModuleScreen("overview", "О сервере", "list", "/api/modules/server-info/overview", [])]);

    public override void MapEndpoints(RouteGroupBuilder routes) =>
        routes.MapGet("/overview", () => new ModuleListItem[]
        {
            new("Q.Sock", "Сервер доступен"),
        });
}
