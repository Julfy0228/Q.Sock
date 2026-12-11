namespace Q.Sock.Shared.Plugins;

/// <summary>Plugin entry point. Host-specific types are provided as generic arguments so Shared does not reference ASP.NET Core.</summary>
public abstract class ServerModule<TServices, TConfiguration, TEndpoints>
{
    public abstract ModuleManifest Manifest { get; }
    public virtual string? AuthorizationPolicy => null;
    public virtual bool IsConfigured(TConfiguration configuration) => true;
    public virtual void ConfigureServices(TServices services, TConfiguration configuration) { }
    public virtual Task InitializeAsync(IServiceProvider services, CancellationToken token) => Task.CompletedTask;
    public abstract void MapEndpoints(TEndpoints routes);
}
