using Microsoft.Extensions.DependencyInjection;

namespace ZenMapper;

/// <summary>Registers generated compositions with Microsoft dependency injection.</summary>
public static class ZenMapperServiceCollectionExtensions
{
    /// <summary>Shares a mapper instance through its concrete type and IMapper.</summary>
    public static IServiceCollection AddZenMapper<TMapper>(this IServiceCollection services, TMapper mapper)
        where TMapper : class, IMapper
        => services.AddSingleton(mapper).AddSingleton<IMapper>(mapper);

    /// <summary>Uses one factory-created mapper per scope for both service types.</summary>
    public static IServiceCollection AddZenMapper<TMapper>(this IServiceCollection services, Func<IServiceProvider, TMapper> factory)
        where TMapper : class, IMapper
        => services.AddScoped(factory).AddScoped<IMapper>(static provider => provider.GetRequiredService<TMapper>());
}
