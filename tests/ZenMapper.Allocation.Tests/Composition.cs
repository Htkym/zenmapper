using Microsoft.Extensions.DependencyInjection;

namespace ZenMapper.Allocation.Tests.Composition;

public class Input { public int Amount { get; set; } }
public class Output { public int Amount { get; set; } }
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
