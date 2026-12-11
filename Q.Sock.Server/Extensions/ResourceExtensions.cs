using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Q.Sock.Server.Providers;
using Q.Sock.Shared;

namespace Q.Sock.Server.Extensions;

public static class ResourceExtensions
{
    public static RouteHandlerBuilder AddSharedResource(
        this WebApplication app,
        string route,
        string path,
        string contentType)
    {
        app.Services
            .GetRequiredService<SharedFileVersionProvider>()
            .Register(route, path);
        return app.MapGet(route, (HttpContext context) =>
        {
            bool supportsBrotli = context.Request.GetTypedHeaders()
                .AcceptEncoding.Any(x =>
                    string.Equals(x.Value.Value, "br",
                        StringComparison.OrdinalIgnoreCase)
                    && (x.Quality ?? 1) > 0);

            var (stream, isCompressed) =
                Resources.Open(path, supportsBrotli);

            if (stream is null)
                return Results.NotFound();

            context.Response.Headers.Vary = "Accept-Encoding";

            if (isCompressed)
                context.Response.Headers.ContentEncoding = "br";

            return Results.Stream(stream, contentType);
        });
    }

    public static IServiceCollection AddSharedResourceVersioning(
    this IServiceCollection services)
    {
        var descriptor = services.Last(x =>
            x.ServiceType == typeof(IFileVersionProvider));

        var defaultType = descriptor.ImplementationType
            ?? throw new InvalidOperationException(
                "Default file version provider not found.");

        services.Remove(descriptor);
        services.AddSingleton(defaultType);

        services.AddSingleton(sp =>
            new SharedFileVersionProvider(
                (IFileVersionProvider)sp.GetRequiredService(defaultType)));

        services.AddSingleton<IFileVersionProvider>(sp =>
            sp.GetRequiredService<SharedFileVersionProvider>());

        return services;
    }
}