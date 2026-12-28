using System.Runtime.CompilerServices;

namespace ZenMapper.Zendiator;

/// <summary>Maps async sequences without collecting them in memory.</summary>
public static class ZenMapperStreamExtensions
{
    /// <summary>Transforms each element on demand and forwards cancellation and disposal upstream.</summary>
    public static async IAsyncEnumerable<TDestination> MapStreamAsync<TSource, TDestination>(
        this IAsyncEnumerable<TSource> source, IMapper mapper, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(mapper);
        var typed = mapper as ITypedMapper<TSource, TDestination>;
        await foreach (var item in source.WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return typed is null ? mapper.Map<TSource, TDestination>(in item) : typed.Map(in item);
        }
    }
}
