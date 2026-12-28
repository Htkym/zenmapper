using System.Runtime.CompilerServices;

namespace ZenMapper;

public static class ZenMapperQueryableExtensions
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static IQueryable<TDestination> ProjectTo<TSource, TDestination, TProjector>(
        this IQueryable<TSource> source)
        where TProjector : ITypedProjector<TSource, TDestination>
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Select(TProjector.Projection);
    }
}
