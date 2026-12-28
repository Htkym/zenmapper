using global::Zendiator;

namespace ZenMapper.Zendiator;

/// <summary>Adds the typed response mapping step to a request.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
[Middleware(typeof(MapResultMiddleware<,>))]
public sealed class MapResultToAttribute : Attribute;

/// <summary>Describes a response that can map itself in the current service scope.</summary>
public interface IMappedResponse<TResponse>
{
    /// <summary>Returns the response after applying its declared map.</summary>
    TResponse Map(IMapper mapper);
}

/// <summary>Wraps the source until response middleware has mapped it.</summary>
public readonly struct MappedResponse<TSource, TDestination> : IMappedResponse<MappedResponse<TSource, TDestination>>
{
    private readonly TSource? _source;
    private readonly TDestination? _value;
    private readonly bool _mapped;

    /// <summary>Stores the source returned by the handler.</summary>
    public MappedResponse(TSource source) => _source = source;

    private MappedResponse(TDestination value)
    {
        _value = value;
        _mapped = true;
    }

    /// <summary>Gets the mapped response. Throws if the mapping step has not run.</summary>
    public TDestination Value => _mapped ? _value! : throw new InvalidOperationException("Configure MapResultTo on this route.");

    /// <summary>Maps the source once or returns an already mapped response unchanged.</summary>
    public MappedResponse<TSource, TDestination> Map(IMapper mapper) => _mapped ? this : new(mapper.Map<TSource, TDestination>(_source!));
}

/// <summary>Maps a successful handler response in the current scope.</summary>
[Middleware]
public sealed class MapResultMiddleware<TRequest, TResponse>(IMapper mapper)
    where TResponse : IMappedResponse<TResponse>
{
    /// <summary>Applies the response contract after the handler returns.</summary>
    public TResponse After(in TRequest request, TResponse result) => result.Map(mapper);
}
