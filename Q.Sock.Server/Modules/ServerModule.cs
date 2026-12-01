using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Modules;

public abstract class ServerModule
{
    public abstract string Id { get; }
    public abstract string Version { get; }

    public virtual bool IsEnabled(IConfiguration configuration) => true;
    public virtual void ConfigureServices(IServiceCollection services, IConfiguration configuration) { }
    public virtual Task Initialize(IServiceProvider services) => Task.CompletedTask;
    public virtual void MapEndpoints(WebApplication app) { }
    public virtual UiModule? Describe(IWebHostEnvironment environment) => null;
}
