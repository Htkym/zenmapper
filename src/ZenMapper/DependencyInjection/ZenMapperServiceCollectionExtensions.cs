using Microsoft.Extensions.DependencyInjection;

namespace ZenMapper;

public static class ZenMapperServiceCollectionExtensions
{
    public static IServiceCollection AddZenMapper<TMapper>(this IServiceCollection services, TMapper mapper)
        where TMapper : class, IMapper
        => services.AddSingleton(mapper).AddSingleton<IMapper>(mapper);

    public static IServiceCollection AddZenMapper<TMapper>(this IServiceCollection services, Func<IServiceProvider, TMapper> factory)
        where TMapper : class, IMapper
        => services.AddScoped(factory).AddScoped<IMapper>(static provider => provider.GetRequiredService<TMapper>());
}
