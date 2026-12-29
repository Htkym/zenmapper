namespace ZenMapper.Generator.Tests;

public sealed partial class Generation
{
    [Theory]
    [InlineData("Child", "ChildDto")]
    [InlineData("Child[]", "ChildDto[]")]
    public void TryMapRejectsUnvalidatedChildEnums(string sourceType, string targetType)
    {
        var input = Compile($$"""
            public enum X { Ready = 1 }
            public enum Y { Ready = 2 }
            public record Child(X State);
            public record ChildDto(Y State);
            public record Parent({{sourceType}} Part);
            public record ParentDto({{targetType}} Part);
            public class P : Profile
            {
                public P()
                {
                    CreateMap<Child, ChildDto>();
                    CreateMap<Parent, ParentDto>().EnableTryMap();
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(input, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == "ZMAP0002" && d.GetMessage().Contains("Part"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void TryMapChecksInheritedEnumRules(bool baseFirst, bool explicitConversion)
    {
        const string parent = "CreateMap<A, B>().ForMember(d => d.State, o => o.MapFrom(s => s.Original));";
        var input = Compile($$"""
            public enum X { Ready = 1 }
            public enum Y { Ready = 2 }
            public class A { public X Original { get; set; } }
            public class B { public Y State { get; set; } }
            public class Child : A { }
            public class ChildDto : B { }
            public class P : Profile
            {
                public P()
                {
                    {{(explicitConversion ? "CreateMap<X, Y>().ConvertUsing(s => Y.Ready);" : "")}}
                    {{(baseFirst ? parent : "")}}
                    CreateMap<Child, ChildDto>().IncludeBase<A, B>().EnableTryMap();
                    {{(baseFirst ? "" : parent)}}
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        if (explicitConversion)
        {
            Assert.Empty(diagnostics);
            Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken)
                .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
        }
        else Assert.Contains(diagnostics, d => d.Id == "ZMAP0002" && d.GetMessage().Contains("State"));
    }

    [Theory]
    [InlineData("X", "Y")]
    [InlineData("X?", "Y?")]
    public void FlattenedEnumReverseNeedsAnExplicitInverse(string sourceType, string targetType)
    {
        var input = Compile($$"""
            public enum X { Ready = 1, Waiting = 2 }
            public enum Y { Ready = 2, Waiting = 1 }
            public struct Child { public {{sourceType}} State { get; set; } }
            public record A(Child Child);
            public record B({{targetType}} ChildState);
            public class P : Profile { public P() => CreateMap<A, B>().ReverseMap(); }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(output.GetDiagnostics(TestContext.Current.CancellationToken), d => d.Id == "CS0266");
        Assert.Contains(diagnostics, d => d.Id == "ZMAP0005");
    }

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
