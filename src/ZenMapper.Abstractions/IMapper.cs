using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace ZenMapper;

/// <summary>Provides the generated create operation for one type pair.</summary>
public interface ITypedMapper<TSource, out TDestination>
{
    /// <summary>Creates a destination using the declared source type.</summary>
    TDestination Map(in TSource source);

    /// <summary>Checks the exact destination before mapping through a variant interface.</summary>
    protected internal TDestination MapExact(in TSource source, Type destinationType) =>
        destinationType == typeof(TDestination) ? Map(in source) : throw IMapper.Missing<TSource>(destinationType);
}

/// <summary>Updates a mutable reference destination in place.</summary>
public interface ITypedUpdater<TSource, in TDestination>
{
    /// <summary>Applies every enabled assignment, including equal values.</summary>
    void MapInto(in TSource source, TDestination destination);

    /// <summary>Rejects contravariant matches before the first write.</summary>
    protected internal void MapIntoExact(in TSource source, TDestination destination, Type destinationType)
    {
        if (destinationType != typeof(TDestination)) throw IMapper.Missing<TSource>(destinationType);
        MapInto(in source, destination);
    }
}

/// <summary>Applies optional fields to an existing object.</summary>
public interface ITypedPatcher<TSource, TDestination>
{
    /// <summary>Returns the members whose values actually changed.</summary>
    PatchResult<TDestination> Patch(in TSource source, TDestination destination);
}

/// <summary>Decides whether to keep the proposed changes.</summary>
public interface IPatchGuard<TDestination>
{
    /// <summary>Returns false to restore the values recorded before the patch.</summary>
    bool Accept(TDestination destination, PatchMask<TDestination> mask);
}

/// <summary>Applies a patch with rollback on rejection or exception.</summary>
public interface IGuardedPatcher<TSource, TDestination>
{
    /// <summary>Resolves a canonical bit position to its destination property name.</summary>
    bool TryGetMemberName(ushort memberId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? memberName);
    /// <summary>Runs the guard for nonempty changes and restores rejected writes in reverse order.</summary>
    PatchResult<TDestination> Patch<TGuard>(in TSource source, TDestination destination, ref TGuard guard)
        where TGuard : struct, IPatchGuard<TDestination>;
}

/// <summary>Converts a registered pair with structured conversion errors.</summary>
public interface ITypedFallibleMapper<TSource, TDestination>
{
    /// <summary>Returns ordered errors when a declared conversion fails.</summary>
    MapResult<TDestination> TryMap(in TSource source);
}

/// <summary>Writes projected elements into caller-owned memory.</summary>
public interface ITypedBufferMapper<TSource, TDestination>
{
    /// <summary>Requires at least one destination slot per source element.</summary>
    void MapInto(ReadOnlySpan<TSource> source, Span<TDestination> destination);
}

/// <summary>Exposes a provider-readable projection for a single pair.</summary>
public interface ITypedProjector<TSource, TDestination>
{
    /// <summary>Gets the cached expression used by Queryable.Select.</summary>
    static abstract Expression<Func<TSource, TDestination>> Projection { get; }
}

/// <summary>Dispatches operations within a single generated composition.</summary>
public interface IMapper
{
    /// <summary>Maps the statically known pair without boxing a struct source.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    sealed TDestination Map<TSource, TDestination>(in TSource source)
    {
        if (this is not ITypedMapper<TSource, TDestination> typed) throw Missing<TSource>(typeof(TDestination));
        return typeof(TDestination).IsValueType ? typed.Map(in source) : typed.MapExact(in source, typeof(TDestination));
    }

    /// <summary>Selects a registered source at run time. Prefer the two-type overload for value types.</summary>
    TDestination Map<TDestination>(object source);
    /// <summary>Overwrites mapped properties on an existing instance.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    sealed void MapInto<TSource, TDestination>(in TSource source, TDestination destination)
    {
        if (this is not ITypedUpdater<TSource, TDestination> typed) throw Missing<TSource>(typeof(TDestination));
        typed.MapIntoExact(in source, destination, typeof(TDestination));
    }

    /// <summary>Validates capacity before writing the mapped elements in order.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    sealed void MapInto<TSource, TDestination>(ReadOnlySpan<TSource> source, Span<TDestination> destination)
    {
        if (this is ITypedBufferMapper<TSource, TDestination> typed) typed.MapInto(source, destination);
        else throw Missing<TSource>(typeof(TDestination));
    }

    /// <summary>Skips omitted and unchanged fields and returns a typed change mask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    sealed PatchResult<TDestination> Patch<TSource, TDestination>(in TSource source, TDestination destination) =>
        this is ITypedPatcher<TSource, TDestination> typed ? typed.Patch(in source, destination) : throw Missing<TSource>(typeof(TDestination));

    /// <summary>Checks fallible conversions before constructing the destination.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    sealed MapResult<TDestination> TryMap<TSource, TDestination>(in TSource source) =>
        this is ITypedFallibleMapper<TSource, TDestination> typed ? typed.TryMap(in source) : throw Missing<TSource>(typeof(TDestination));

    /// <summary>Returns a deferred query that selects the configured projection.</summary>
    IQueryable<TDestination> ProjectTo<TSource, TDestination>(IQueryable<TSource> query);

    internal static InvalidOperationException Missing<TSource>(Type destinationType) =>
        new($"No registered mapping for this operation from {typeof(TSource)} to {destinationType}.");
}

/// <summary>Selects the profiles for a generated partial mapper class.</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class ZenMapperCompositionAttribute(params Type[] profileTypes) : Attribute
{
    /// <summary>Gets the selected profile types. An empty list includes every local profile.</summary>
    public Type[] ProfileTypes { get; } = profileTypes;
}

/// <summary>Blocks convention-based copying, including implicit reverse mappings.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true)]
public sealed class MapSensitiveAttribute : Attribute;
