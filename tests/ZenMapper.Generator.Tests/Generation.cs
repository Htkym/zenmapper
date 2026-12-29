using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using ZenMapper.SourceGenerator;

namespace ZenMapper.Generator.Tests;

public sealed partial class Generation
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
    [InlineData("CreateMap<A, B>().BeforeMap((s,d)=>d.X=1).EnableProjection();", "public int X {get;set;}", "ZMAP0007")]
    [InlineData("CreateMap<A, B>().EnableProjection().ForMember(d=>d.X,o=>o.MapFrom(s=>{return s.X;}));", "public int X {get;set;}", "ZMAP0007")]
    [InlineData("CreateMap<A, B>().EnablePatch();", "public int X {get;init;}", "ZMAP0008")]
    [InlineData("CreateMap<A, B>().EnablePatch();", "public int X {get;set;}", "ZMAP0010")]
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
    public void ConstructorInliningTracksMemberAndConstructorChangesInOtherFiles()
    {
        const string models = """
            namespace Demo;
            public sealed class Item
            {
                public int Count { get; set; }
                public string Name { get; set; } = "";
            }
            public sealed class Dto
            {
                public Dto() {}
                public Dto(int count, string name) { this.Count = count; this.Name = name; }
                public int Count { get; set; }
                public string Name { get; set; } = "";
            }
            """;
        var token = TestContext.Current.CancellationToken;
        var profile = Compile("public class P : Profile { public P() { CreateMap<Item, Dto>(); } }");
        var driver = Driver();

        void Verify(string input, int arguments)
        {
            var source = profile.AddSyntaxTrees(CSharpSyntaxTree.ParseText(input, path: "Models.cs", cancellationToken: token));
            driver = driver.RunGeneratorsAndUpdateCompilation(source, out var output, out var diagnostics, token);
            Assert.Empty(diagnostics);
            CheckCompilation(output);
            var creations = output.SyntaxTrees.Except(source.SyntaxTrees).SelectMany(t => t.GetRoot(token).DescendantNodes())
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ObjectCreationExpressionSyntax>()
                .Where(e => e.Type.ToString() == "global::Demo.Dto").ToArray();
            Assert.NotEmpty(creations);
            Assert.All(creations, e => Assert.Equal(arguments, e.ArgumentList!.Arguments.Count));
        }

        Verify(models, 0);
        Verify(models.Replace("public Dto() {}", "public Dto() { throw new System.Exception(); }"), 2);
        Verify(models.Replace("this.Count = count;", "this.Count = checked(count + 1);"), 2);
        Verify(models.Replace("this.Count = count; this.Name = name;", "this.Name = name; this.Count = count;"), 2);
        Verify(models.Replace("= \"\";", "= System.Guid.NewGuid().ToString();"), 2);
        Verify(models.Replace("get; set;", "get; init;"), 2);
        Verify(models.Replace("int Count { get; set; }", "int Count { get => 0; set => System.Console.WriteLine(value); }"), 2);
        Verify(models, 0);
    }

    [Fact]
    public void OnlyWidePlainCopiesOptimizeOnFirstCall()
    {
        const string fields = """
            public long Id { get; set; }
            public string? Name { get; set; }
            public int Count { get; set; }
            public decimal Price { get; set; }
            public decimal Total { get; set; }
            """;
        var source = Compile($$"""
            public sealed class Line { {{fields}} }
            public sealed class LineDto { {{fields}} }
            public sealed class Order { {{fields}} public double Tax { get; set; } }
            public sealed class OrderDto { {{fields}} public double Tax { get; set; } }
            public sealed class Adjusted { {{fields}} public double Tax { get; set; } }
            public sealed class P : Profile
            {
                public P()
                {
                    CreateMap<Line, LineDto>();
                    CreateMap<Order, OrderDto>();
                    CreateMap<Order, Adjusted>().ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Count));
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        CheckCompilation(output);
        var methods = output.GetTypeByMetadataName("Demo.PMaps")!.GetMembers().OfType<IMethodSymbol>();
        var optimized = Assert.Single(methods, m =>
            (m.MethodImplementationFlags & System.Reflection.MethodImplAttributes.AggressiveOptimization) != 0);
        Assert.Equal("MapToOrderDto", optimized.Name);
        Assert.Equal(RefKind.None, Assert.Single(optimized.Parameters).RefKind);
        Assert.True(optimized.MethodImplementationFlags.HasFlag(System.Reflection.MethodImplAttributes.AggressiveInlining));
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

    [Theory]
    [InlineData("CreateMap<Original,Dto>().ReverseMap();", "ZMAP0011")]
    [InlineData("CreateMap<Original,Dto>().ForMember(d=>d.Secret,o=>o.Condition(s=>false)); CreateMap<Child,ChildDto>().IncludeBase<Original,Dto>().EnableProjection();", "ZMAP0007")]
    public void DerivedAndReversedRulesAreCheckedAfterComposition(string statements, string id)
    {
        var source = Compile($$"""
            public class Original { public string Secret { get; set; } = ""; }
            public class Dto { [MapSensitive] public string Secret { get; set; } = ""; }
            public class Child : Original;
            public class ChildDto : Dto;
            public class P : Profile { public P() { {{statements}} } }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == id);
    }

    [Theory]
    [InlineData("CreateMap<Input,Result>().CloneReferences().EnableProjection();")]
    [InlineData("CreateMap<Input,Result>().ConvertUsing(s=>P.Build(s)).EnableProjection();")]
    public void RejectsInconsistentProjection(string rule)
    {
        var source = Compile($$"""
            public record Input(System.Collections.Generic.List<int> Values);
            public record Result(System.Collections.Generic.List<int> Values);
            public class P : Profile
            {
                public P() { {{rule}} }
                public static Result Build(Input item) => new(item.Values);
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == "ZMAP0007");
    }

    [Theory]
    [InlineData(".EnablePatch()", "ZMAP0008")]
    [InlineData(".EnableTryMap().EnablePatch()", "ZMAP0002")]
    public void PolymorphicFailuresCannotBypassPatchPreflight(string options, string diagnostic)
    {
        var source = Compile($$"""
            public abstract class Item;
            public abstract class Output;
            public sealed class Child : Item { public string Value => "invalid"; }
            public sealed class ChildDto : Output { public int Value { get; set; } }
            public record Edit(PatchValue<int> Id, Item Item);
            public class Model { public int Id { get; set; } public Output Item { get; set; } = null!; }
            public class Orders : Profile
            {
                public Orders()
                {
                    CreateMap<Child, ChildDto>().EnableTryMap();
                    CreateMap<Item, Output>().Include<Child, ChildDto>();
                    CreateMap<Edit, Model>(){{options}};
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out _, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Contains(diagnostics, d => d.Id == diagnostic);
    }

    [Fact]
    public void ProjectorsStayLocalToTheirComposition()
    {
        var source = Compile("""
            public record Input(int X);
            public record Result(int X);
            public record AInput(int X);
            public class A : Profile
            {
                public A()
                {
                    CreateMap<Input, Result>().EnableProjection();
                    CreateMap<AInput, Result>().EnableProjection();
                }
            }
            public class B : Profile { public B() => CreateMap<Input, Result>().ForMember(d => d.X, o => o.MapFrom(s => -s.X)).EnableProjection(); }
            [ZenMapperComposition(typeof(A))] public sealed partial class First;
            [ZenMapperComposition(typeof(B))] public sealed partial class Second;
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        CheckCompilation(output);
    }

    [Fact]
    public void WideModelsRetainHighBitsAndSpillAllErrors()
    {
        var fields = Enumerable.Range(0, 130);
        var values = string.Join(" ", fields.Select(i => $"public int P{i} {{get;set;}}"));
        var text = string.Join(" ", fields.Select(i => $"public string P{i} => \"bad\";"));
        var patch = string.Join(" ", fields.Select(i => $"public PatchValue<int> P{i} {{get;set;}}"));
        var source = Compile($$"""
            public class Entity { {{values}} }
            public class Request { {{patch}} }
            public class Raw { {{text}} }
            public class P : Profile
            {
                public P()
                {
                    CreateMap<Request,Entity>().EnablePatch();
                    CreateMap<Raw,Entity>().EnableTryMap();
                }
            }
            public static class Probe
            {
                public static bool Check()
                {
                    var entity = new Entity();
                    var mask = PMaps.PatchEntity(new Request { P64=1, P127=2 }, entity).Mask;
                    var overflow = PMaps.PatchEntity(new Request { P128=3 }, entity).Mask;
                    var result = PMaps.TryMapToEntity(new Raw());
                    if (mask.High != (1UL | (1UL << 63)) || mask.Overflowed || !overflow.Overflowed ||
                        entity.P64 != 1 || entity.P127 != 2 || entity.P128 != 3 || result.ErrorCount != 130) return false;
                    for (int i = 0; i < 130; i++)
                        if (result.GetError(i).MemberId != i || result.GetError(i).MemberName != "P" + i) return false;
                    return true;
                }
            }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(source, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        using var stream = new MemoryStream();
        var result = output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.True((bool)assembly.GetType("Demo.Probe")!.GetMethod("Check")!.Invoke(null, null)!);
    }

    private static void CheckCompilation(Compilation output)
    {
        using var stream = new MemoryStream();
        var emit = output.Emit(stream);
        Assert.True(emit.Success, string.Join("\n", emit.Diagnostics));
    }
}
