namespace ZenMapper;

/// <summary>Controls ownership of reference-type members.</summary>
public enum ReferenceHandling : byte
{
    /// <summary>Shares references for matching member types.</summary>
    Shallow = 0,
    /// <summary>Maps nested objects and creates new collections.</summary>
    DeepClone = 1
}

/// <summary>Computes a member with a service resolved for the current scope.</summary>
public interface IValueResolver<TSource, in TDestination, out TDestMember>
{
    /// <summary>Computes the candidate value from the source and current destination.</summary>
    TDestMember Resolve(in TSource source, TDestination destination);
}

/// <summary>Converts the complete source using a registered service.</summary>
public interface ITypeConverter<TSource, out TDestination>
{
    /// <summary>Creates the destination value.</summary>
    TDestination Convert(in TSource source);
}

/// <summary>Converts a complete source and reports expected input failures.</summary>
public interface ITryTypeConverter<TSource, TDestination>
{
    /// <summary>Returns false on a conversion error and may supply a custom message.</summary>
    bool TryConvert(in TSource source, out TDestination destination, out string? errorMessage);
}

/// <summary>Declare unconditional mapping chains in the constructor for compile-time analysis.</summary>
public abstract class Profile
{
    /// <summary>Starts a declaration that the generator binds at compile time.</summary>
    protected MapExpression<TSource, TDestination> CreateMap<TSource, TDestination>() => default;
}

/// <summary>Declares operations for a type pair without storing runtime configuration.</summary>
public readonly struct MapExpression<TSource, TDestination>
{
    /// <summary>Configures one destination property.</summary>
    public MapExpression<TSource, TDestination> ForMember<TMember>(
        Func<TDestination, TMember> destinationMember,
        Action<MemberOptions<TSource, TDestination, TMember>> memberOptions) => default;

    /// <summary>Binds a named constructor parameter.</summary>
    public MapExpression<TSource, TDestination> ForCtorParam(
        string ctorParamName,
        Action<CtorParamOptions<TSource, object>> paramOptions) => default;

    /// <summary>Binds a named constructor parameter with an explicit parameter type.</summary>
    public MapExpression<TSource, TDestination> ForCtorParam<TParam>(
        string ctorParamName,
        Action<CtorParamOptions<TSource, TParam>> paramOptions) => default;

    /// <summary>Selects a factory before assigning mutable properties.</summary>
    public MapExpression<TSource, TDestination> ConstructUsing(
        Func<TSource, TDestination> constructor) => default;

    /// <summary>Delegates object creation to an injected converter.</summary>
    public MapExpression<TSource, TDestination> ConvertUsing<TConverter>()
        where TConverter : ITypeConverter<TSource, TDestination> => default;

    /// <summary>Uses the supplied expression as the complete map.</summary>
    public MapExpression<TSource, TDestination> ConvertUsing(
        Func<TSource, TDestination> converter) => default;

    /// <summary>Enables fallible mapping with an injected converter.</summary>
    public MapExpression<TSource, TDestination> TryConvertUsing<TTryConverter>()
        where TTryConverter : ITryTypeConverter<TSource, TDestination> => default;

    /// <summary>Dispatches matching derived values to a registered pair.</summary>
    public MapExpression<TSource, TDestination> Include<TDerivedSource, TDerivedDestination>()
        where TDerivedSource : TSource
        where TDerivedDestination : TDestination => default;

    /// <summary>Inherits explicit rules from an existing base pair.</summary>
    public MapExpression<TSource, TDestination> IncludeBase<TBaseSource, TBaseDestination>() => default;

    /// <summary>Runs after construction and before mutable assignments.</summary>
    public MapExpression<TSource, TDestination> BeforeMap(
        Action<TSource, TDestination> beforeFunction) => default;

    /// <summary>Runs after all assignments complete.</summary>
    public MapExpression<TSource, TDestination> AfterMap(
        Action<TSource, TDestination> afterFunction) => default;

    /// <summary>Selects reference sharing or recursive mapping.</summary>
    public MapExpression<TSource, TDestination> WithReferenceHandling(
        ReferenceHandling mode) => default;

    /// <summary>Requests independent copies of nested references.</summary>
    public MapExpression<TSource, TDestination> CloneReferences() => default;

    /// <summary>Requires a rule or Ignore for each mapped destination property.</summary>
    public MapExpression<TSource, TDestination> StrictExplicitMembers() => default;

    /// <summary>Generates compare-before-write updates and typed member tokens.</summary>
    public MapExpression<TSource, TDestination> EnablePatch() => default;

    /// <summary>Generates a result-returning conversion with invariant parsing.</summary>
    public MapExpression<TSource, TDestination> EnableTryMap() => default;

    /// <summary>Generates a cached expression and rejects incompatible rules.</summary>
    public MapExpression<TSource, TDestination> EnableProjection() => default;

    /// <summary>Derives inverse bindings for direct transfers and one level of flattening.</summary>
    public ReverseMapExpression<TDestination, TSource> ReverseMap() => default;
}

/// <summary>Extends the inverse map with explicit rules.</summary>
public readonly struct ReverseMapExpression<TDestination, TSource>
{
    /// <summary>Overrides an inferred reverse property binding.</summary>
    public ReverseMapExpression<TDestination, TSource> ForMember<TMember>(
        Func<TSource, TMember> destinationMember,
        Action<MemberOptions<TDestination, TSource, TMember>> memberOptions) => default;

    /// <summary>Binds a constructor parameter on the reverse path.</summary>
    public ReverseMapExpression<TDestination, TSource> ForCtorParam(
        string ctorParamName,
        Action<CtorParamOptions<TDestination, object>> paramOptions) => default;

    /// <summary>Binds a typed constructor parameter on the reverse path.</summary>
    public ReverseMapExpression<TDestination, TSource> ForCtorParam<TParam>(
        string ctorParamName,
        Action<CtorParamOptions<TDestination, TParam>> paramOptions) => default;

    /// <summary>Selects a factory before assigning mutable properties on the reverse path.</summary>
    public ReverseMapExpression<TDestination, TSource> ConstructUsing(
        Func<TDestination, TSource> constructor) => default;

    /// <summary>Generates a cached projection for the reverse path.</summary>
    public ReverseMapExpression<TDestination, TSource> EnableProjection() => default;

    /// <summary>Requires explicit bindings on the reverse path.</summary>
    public ReverseMapExpression<TDestination, TSource> StrictExplicitMembers() => default;
}

/// <summary>Declares the source and assignment conditions for one property.</summary>
public readonly struct MemberOptions<TSource, TDestination, TMember>
{
    /// <summary>Uses an inline expression instead of the naming convention.</summary>
    public void MapFrom<TSourceMember>(Func<TSource, TSourceMember> mapExpression) { }
    /// <summary>Resolves this member through a scoped service.</summary>
    public void MapFrom<TResolver>() where TResolver : IValueResolver<TSource, TDestination, TMember> { }
    /// <summary>Parses the selected text and optionally replaces the default error code.</summary>
    public void TryParseFrom(Func<TSource, string?> sourceTextSelector, string? errorCode = null) { }
    /// <summary>Omits the property from generated assignments and projections.</summary>
    public void Ignore() { }
    /// <summary>Checks the source before evaluating the member.</summary>
    public void PreCondition(Func<TSource, bool> condition) { }
    /// <summary>Checks the candidate value against the current destination before assigning.</summary>
    public void Condition(Func<TSource, TDestination, TMember, bool> condition) { }
    /// <summary>Checks the source after evaluating the candidate.</summary>
    public void Condition(Func<TSource, bool> condition) { }
    /// <summary>Supplies a constant fallback for a null value.</summary>
    public void NullSubstitute(TMember nullSubstitute) { }
}

/// <summary>Declares an input for a destination constructor.</summary>
public readonly struct CtorParamOptions<TSource, TParam>
{
    /// <summary>Supplies the expression for the named argument.</summary>
    public void MapFrom<TSourceMember>(Func<TSource, TSourceMember> mapExpression) { }
}
