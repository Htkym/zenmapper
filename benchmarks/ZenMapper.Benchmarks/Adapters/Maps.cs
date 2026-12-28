using Mapster;

namespace ZenMapper.Benchmarks;

internal static class Maps
{
    internal static readonly MapoMaps Mapo = new();
    internal static readonly MapoUpdate Update = new();
    internal static readonly MapsterMaps CodeGen = new();
    internal static readonly ZMapper.Mapper Z = ZMapper.Mapper.Create();

    static Maps() => new MapsterRules().Register(TypeAdapterConfig.GlobalSettings);
}
