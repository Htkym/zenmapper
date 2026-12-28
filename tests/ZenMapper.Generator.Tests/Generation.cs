using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using ZenMapper.SourceGenerator;

namespace ZenMapper.Generator.Tests;

public sealed class Generation
{
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    private static CSharpCompilation Compile(string text) =>
        CSharpCompilation.Create("Customer", [CSharpSyntaxTree.ParseText("using ZenMapper; namespace Demo;\n" + text, path: "Profile.cs")],
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static GeneratorDriver Driver() => CSharpGeneratorDriver.Create(
        [new ZenMapperIncrementalGenerator().AsSourceGenerator()],
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, true));

    [Theory]
    [InlineData("CreateMap<A, B>();", "public int Y {get;set;}", "ZMAP0001")]
    [InlineData("if (true) CreateMap<A, B>();", "", "ZMAP0002")]
    [InlineData("foreach (var i in new[]{1}) CreateMap<A,B>();", "", "ZMAP0002")]
    [InlineData("var rule = CreateMap<A, B>();", "", "ZMAP0002")]
    [InlineData("CreateMap<A, B>();", "public string X {get;set;} = null!;", "ZMAP0003")]
    [InlineData("CreateMap<A, B>();", "public string Name {get;set;} = null!;", "ZMAP0004")]
    [InlineData("CreateMap<A, B>().ForMember(d=>d.Y,o=>o.MapFrom(s=>s.X*2)).ReverseMap();", "public int Y {get;set;}", "ZMAP0005")]
    [InlineData("CreateMap<A, B>();", "public B? Next {get;set;}", "ZMAP0006")]
    [InlineData("CreateMap<A, B>();CreateMap<A, B>();", "public int X {get;set;}", "ZMAP0009")]
    [InlineData("CreateMap<A, B>();", "public int Secret {get;set;}", "ZMAP0011")]
    [InlineData("CreateMap<A, B>().StrictExplicitMembers();", "public int X {get;set;}", "ZMAP0012")]
    public void ReportsConfigurationErrorsAtSource(string statements, string property, string id)
    {
        var source = Compile($$"""
            public class A
            {
                public int X {get;set;}
                public string? Name {get;set;}
                public A? Next {get;set;}
                [MapSensitive] public int Secret {get;set;}
            }
            public class B { {{property}} }
            public class P : Profile { public P() { {{statements}} } }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == id && d.Location.SourceTree == source.SyntaxTrees.Single());
        Assert.DoesNotContain(diagnostics, d => d.Id == "CS8785");
    }

    [Fact]
    public void UnrelatedEditReusesGeneratedMaps()
    {
        var source = Compile("""
            public record Item(int X);
            public record Dto(int X);
            public class P : Profile { public P() => CreateMap<Item,Dto>(); }
            """);
        var other = CSharpSyntaxTree.ParseText("class Unrelated {}", path: "Other.cs", cancellationToken: TestContext.Current.CancellationToken);
        var driver = Driver().RunGenerators(source.AddSyntaxTrees(other), TestContext.Current.CancellationToken);
        driver = driver.RunGeneratorsAndUpdateCompilation(source.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Edited {}", path: "Other.cs", cancellationToken: TestContext.Current.CancellationToken)),
            out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        CheckCompilation(output);
        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Equal(2, result.GeneratedSources.Length);
        Assert.All(result.TrackedSteps["GeneratedMaps"].SelectMany(s => s.Outputs), step => Assert.Equal(IncrementalStepRunReason.Cached, step.Reason));
    }

    [Fact]
    public async Task CallsRejectUnknownPairsAndImmutableUpdates()
    {
        var source = Compile("""
            public record Item(int X);
            public record Dto(int X);
            public class P : Profile { public P() => CreateMap<Item,Dto>(); }
            class Usage
            {
                void Use(IMapper mapper, Item item, Dto dto)
                {
                    mapper.MapInto(item,dto);
                    mapper.Map<Dto,Item>(dto);
                    mapper.Map<Item,Dto>(item);
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out var output, out _, TestContext.Current.CancellationToken);
        CheckCompilation(output);
        var result = await output.WithAnalyzers([new MappingCallAnalyzer()]).GetAnalyzerDiagnosticsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(["ZMAP0003", "ZMAP0008"], result.Select(d => d.Id).Order());
    }

    private static void CheckCompilation(Compilation output)
    {
        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
    }
}
