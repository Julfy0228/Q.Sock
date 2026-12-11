using Q.Sock.Shared.Models.Modules;

namespace Q.Sock.Server.Modules;

public abstract class ServerModule
{
    public abstract ModuleManifest Manifest { get; }
    public virtual string? AuthorizationPolicy => null;
    public virtual bool IsConfigured(IConfiguration configuration) => true;

    public virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration) { }
    public virtual Task InitializeAsync(IServiceProvider services, CancellationToken token) => Task.CompletedTask;
    public abstract void MapEndpoints(RouteGroupBuilder routes);
}
