using System.Linq.Expressions;

namespace ZenMapper;

public interface ITypedMapper<TSource, out TDestination>
{
    TDestination Map(in TSource source);
}

public interface ITypedUpdater<TSource, in TDestination>
{
    void MapInto(in TSource source, TDestination destination);
}

public interface ITypedPatcher<TSource, TDestination>
{
    PatchResult<TDestination> Patch(in TSource source, TDestination destination);
}

public interface ITypedFallibleMapper<TSource, TDestination>
{
    MapResult<TDestination> TryMap(in TSource source);
}

public interface ITypedBufferMapper<TSource, TDestination>
{
    void MapInto(ReadOnlySpan<TSource> source, Span<TDestination> destination);
}

public interface ITypedProjector<TSource, TDestination>
{
    static abstract Expression<Func<TSource, TDestination>> Projection { get; }
}

public interface IMapper
{
    TDestination Map<TSource, TDestination>(in TSource source);
    TDestination Map<TDestination>(object source);
    void MapInto<TSource, TDestination>(in TSource source, TDestination destination);
    void MapInto<TSource, TDestination>(ReadOnlySpan<TSource> source, Span<TDestination> destination);
    PatchResult<TDestination> Patch<TSource, TDestination>(in TSource source, TDestination destination);
    MapResult<TDestination> TryMap<TSource, TDestination>(in TSource source);
    IQueryable<TDestination> ProjectTo<TSource, TDestination>(IQueryable<TSource> query);
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ZenMapperCompositionAttribute(params Type[] profileTypes) : Attribute
{
    public Type[] ProfileTypes { get; } = profileTypes;
}

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true)]
public sealed class MapSensitiveAttribute : Attribute;
