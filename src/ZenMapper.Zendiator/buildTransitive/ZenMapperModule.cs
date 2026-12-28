using global::Zendiator;

namespace ZenMapper.Zendiator;

[ZendiatorModule]
internal sealed class ZenMapperModule
{
    public static void Configure(ZendiatorConfiguration configuration)
    {
        configuration.AddOpenMiddleware(typeof(MapResultMiddleware<,>),
            when: static route => !route.HasAttribute<MapResultToAttribute>());
    }
}
