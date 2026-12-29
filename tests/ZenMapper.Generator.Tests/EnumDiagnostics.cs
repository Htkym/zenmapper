namespace ZenMapper.Generator.Tests;

public sealed partial class Generation
{
    [Theory]
    [InlineData("One, Two", "One, two", "", "ZMAP0003")]
    [InlineData("One = 1, Two = 1", "One = 1, Two = 2", "", "ZMAP0003")]
    [InlineData("One = 1, Two = 2", "One = 1, Two = 1", "", "ZMAP0003")]
    [InlineData("One = 1, Two = 2", "One = 2, Two = 1", ".EnableProjection()", "ZMAP0007")]
    [InlineData("One", "One", ".ReverseMap().ConstructUsing(s => new A((X)s.State)).EnableProjection()", "ZMAP0007")]
    public void ReportsUnsafeEnumAndReverseProjectionRules(string source, string target, string options, string id)
    {
        var input = Compile($$"""
            public enum X { {{source}} }
            public enum Y { {{target}} }
            public record A(X State);
            public record B(Y State);
            public class P : Profile { public P() => CreateMap<A, B>(){{options}}; }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(input, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == id);
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8785");
    }
}
