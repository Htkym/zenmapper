namespace ZenMapper;

public enum ReferenceHandling : byte
{
    Shallow = 0,
    DeepClone = 1
}

public interface IValueResolver<TSource, in TDestination, out TDestMember>
{
    TDestMember Resolve(in TSource source, TDestination destination);
}

public interface ITypeConverter<TSource, out TDestination>
{
    TDestination Convert(in TSource source);
}

public interface ITryTypeConverter<TSource, TDestination>
{
    bool TryConvert(in TSource source, out TDestination destination, out string? errorMessage);
}

public abstract class Profile
{
    protected MapExpression<TSource, TDestination> CreateMap<TSource, TDestination>() => default;
}

public readonly struct MapExpression<TSource, TDestination>
{
    public MapExpression<TSource, TDestination> ForMember<TMember>(
        Func<TDestination, TMember> destinationMember,
        Action<MemberOptions<TSource, TDestination, TMember>> memberOptions) => default;

    public MapExpression<TSource, TDestination> ForCtorParam<TParam>(
        string ctorParamName,
        Action<CtorParamOptions<TSource, TParam>> paramOptions) => default;

    public MapExpression<TSource, TDestination> ConstructUsing(
        Func<TSource, TDestination> constructor) => default;

    public MapExpression<TSource, TDestination> ConvertUsing<TConverter>()
        where TConverter : ITypeConverter<TSource, TDestination> => default;

    public MapExpression<TSource, TDestination> ConvertUsing(
        Func<TSource, TDestination> converter) => default;

    public MapExpression<TSource, TDestination> TryConvertUsing<TTryConverter>()
        where TTryConverter : ITryTypeConverter<TSource, TDestination> => default;

    public MapExpression<TSource, TDestination> Include<TDerivedSource, TDerivedDestination>()
        where TDerivedSource : TSource
        where TDerivedDestination : TDestination => default;

    public MapExpression<TSource, TDestination> IncludeBase<TBaseSource, TBaseDestination>() => default;

    public MapExpression<TSource, TDestination> BeforeMap(
        Action<TSource, TDestination> beforeFunction) => default;

    public MapExpression<TSource, TDestination> AfterMap(
        Action<TSource, TDestination> afterFunction) => default;

    public MapExpression<TSource, TDestination> WithReferenceHandling(
        ReferenceHandling mode) => default;

    public MapExpression<TSource, TDestination> CloneReferences() => default;

    public MapExpression<TSource, TDestination> StrictExplicitMembers() => default;

    public MapExpression<TSource, TDestination> EnablePatch() => default;

    public MapExpression<TSource, TDestination> EnableTryMap() => default;

    public MapExpression<TSource, TDestination> EnableProjection() => default;

    public ReverseMapExpression<TDestination, TSource> ReverseMap() => default;
}

public readonly struct ReverseMapExpression<TDestination, TSource>
{
    public ReverseMapExpression<TDestination, TSource> ForMember<TMember>(
        Func<TSource, TMember> destinationMember,
        Action<MemberOptions<TDestination, TSource, TMember>> memberOptions) => default;

    public ReverseMapExpression<TDestination, TSource> ForCtorParam<TParam>(
        string ctorParamName,
        Action<CtorParamOptions<TDestination, TParam>> paramOptions) => default;

    public ReverseMapExpression<TDestination, TSource> StrictExplicitMembers() => default;
}

public readonly struct MemberOptions<TSource, TDestination, TMember>
{
    public void MapFrom<TSourceMember>(Func<TSource, TSourceMember> mapExpression) { }
    public void MapFrom<TResolver>() where TResolver : IValueResolver<TSource, TDestination, TMember> { }
    public void TryParseFrom(Func<TSource, string?> sourceTextSelector, string? errorCode = null) { }
    public void Ignore() { }
    public void PreCondition(Func<TSource, bool> condition) { }
    public void Condition(Func<TSource, TDestination, TMember, bool> condition) { }
    public void Condition(Func<TSource, bool> condition) { }
    public void NullSubstitute(TMember nullSubstitute) { }
}

public readonly struct CtorParamOptions<TSource, TParam>
{
    public void MapFrom<TSourceMember>(Func<TSource, TSourceMember> mapExpression) { }
}
