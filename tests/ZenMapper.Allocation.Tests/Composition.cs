using Microsoft.Extensions.DependencyInjection;

namespace ZenMapper.Allocation.Tests.Composition;

public class Input { public int Amount { get; set; } }
public class Output { public int Amount { get; set; } }
public sealed class ExtendedOutput : Output;
public sealed class Positive : Profile
{
    public Positive() => CreateMap<Input, Output>()
        .ForMember(d => d.Amount, o => o.MapFrom<Exchange>());
}

public sealed class Negative : Profile
{
    public Negative() => CreateMap<Input, Output>()
        .ForMember(d => d.Amount, o => o.MapFrom(s => -s.Amount));
}

public sealed class Exchange : IValueResolver<Input, Output, int>
{
    public int Factor { get; set; } = 2;
    public int Resolve(in Input source, Output destination) => source.Amount * Factor;
}

[ZenMapperComposition(typeof(Positive))]
public sealed partial class ScopedMapper;

[ZenMapperComposition(typeof(Negative))]
public sealed partial class InvertingMapper;

public sealed class CompositionTests
{
    private sealed class ManualMapper : IMapper, ITypedMapper<Input, Output>, ITypedUpdater<Input, Output>
    {
        Output ITypedMapper<Input, Output>.Map(in Input source) => new() { Amount = source.Amount + 1 };
        void ITypedUpdater<Input, Output>.MapInto(in Input source, Output destination) => destination.Amount = source.Amount - 1;
        public T Map<T>(object source) => throw new NotSupportedException();
        public IQueryable<D> ProjectTo<S, D>(IQueryable<S> query) => throw new NotSupportedException();
    }

    [Fact]
    public void TypedContractsAlsoDispatchToHandwrittenImplementations()
    {
        IMapper mapper = new ManualMapper();
        var input = new Input { Amount = 10 };
        var result = mapper.Map<Input, Output>(input);
        Assert.Equal(11, result.Amount);
        mapper.MapInto(input, result);
        Assert.Equal(9, result.Amount);
        Assert.False(mapper is ITypedMapper<Input, object>);
        Assert.False(mapper is ITypedUpdater<Input, ExtendedOutput>);
    }

    [Fact]
    public void GenericMapDoesNotWidenAnUnregisteredDestination()
    {
        static T Map<T>(IMapper mapper, Input input) => mapper.Map<Input, T>(input);
        static T MapArray<T>(IMapper mapper, Input[] input) => mapper.Map<Input[], T>(input);
        var error = Assert.Throws<InvalidOperationException>(() => Map<object>(InvertingMapper.Default, new Input()));
        Assert.Contains(typeof(object).FullName!, error.Message);
        Assert.Throws<InvalidOperationException>(() => Map<object>(new ManualMapper(), new Input()));
        Assert.Throws<InvalidOperationException>(() => MapArray<object[]>(InvertingMapper.Default, [new Input()]));
    }

    [Fact]
    public void GenericUpdateDoesNotPartiallyWriteAnUnregisteredDerivedType()
    {
        static void Update<T>(IMapper mapper, T value) => mapper.MapInto(new Input { Amount = 10 }, value);
        var target = new ExtendedOutput { Amount = 42 };
        Assert.Throws<InvalidOperationException>(() => Update(InvertingMapper.Default, target));
        Assert.Throws<InvalidOperationException>(() => Update(new ManualMapper(), target));
        Assert.Equal(42, target.Amount);
    }

    [Fact]
    public void ConfigurationsAndScopesKeepTheirOwnRules()
    {
        using var provider = new ServiceCollection().AddScoped<Exchange>().AddScopedMapper().BuildServiceProvider();
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        first.ServiceProvider.GetRequiredService<Exchange>().Factor = 3;
        IMapper a = first.ServiceProvider.GetRequiredService<IMapper>();
        IMapper b = second.ServiceProvider.GetRequiredService<IMapper>();
        var input = new Input { Amount = 10 };
        Assert.Equal(30, a.Map<Input, Output>(input).Amount);
        Assert.Equal(-10, InvertingMapper.Default.Map<Input, Output>(input).Amount);
        Assert.Equal(20, b.Map<Input, Output>(input).Amount);
        Assert.Equal(30, a.Map<Input, Output>(input).Amount);
    }
}
