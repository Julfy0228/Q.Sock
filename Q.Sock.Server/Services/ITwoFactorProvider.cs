using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Q.Sock.Server.Services;

/// <summary>Создаёт и проверяет запрос второго фактора для одного способа подтверждения.</summary>
public interface ITwoFactorProvider
{
    /// <summary>Стабильный идентификатор способа, например email или sms.</summary>
    string Id { get; }

    /// <summary>Создаёт ограниченный по времени запрос для настроенного второго фактора пользователя.</summary>
    Task<string> CreateChallengeAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Проверяет ответ и однократно погашает запрос при успехе.</summary>
    Task<bool> VerifyChallengeAsync(
        Guid userId,
        string challengeId,
        string response,
        CancellationToken cancellationToken);
}

public static class TwoFactorServiceCollectionExtensions
{
    public static IServiceCollection AddTwoFactorProvider<TProvider>(this IServiceCollection services)
        where TProvider : class, ITwoFactorProvider
    {
        services.TryAddEnumerable(ServiceDescriptor.Scoped<ITwoFactorProvider, TProvider>());
        return services;
    }
}
