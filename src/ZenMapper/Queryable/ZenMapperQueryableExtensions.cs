using System.Runtime.CompilerServices;

namespace ZenMapper;

/// <summary>Applies a generated projection to a query provider.</summary>
public static class ZenMapperQueryableExtensions
{
    /// <summary>Selects the cached expression without enumerating the query.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IQueryable<TDestination> ProjectTo<TSource, TDestination, TProjector>(
        this IQueryable<TSource> source)
        where TProjector : ITypedProjector<TSource, TDestination>
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Select(TProjector.Projection);
    }
}
