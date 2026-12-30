using Microsoft.CodeAnalysis.CSharp;

namespace ZenMapper.Generator.Tests;

public sealed partial class Generation
{
    [Fact]
    public void GeneratedMethodsExposeTheirSemanticsInTheEditor()
    {
        var input = Compile("""
            public record Edit(PatchValue<int> Count);
            public class Counter { public int Count { get; set; } }
            public class Updates : Profile { public Updates() => CreateMap<Edit, Counter>().EnablePatch(); }
            """);
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        var maps = output.GetTypeByMetadataName("Demo.UpdatesMaps")!;
        var entries = maps.GetMembers("PatchCounter").OfType<Microsoft.CodeAnalysis.IMethodSymbol>();
        var summary = Assert.Single(entries, m => m.Parameters.Length == 2 && m.Parameters[0].RefKind == Microsoft.CodeAnalysis.RefKind.None)
            .GetDocumentationCommentXml(cancellationToken: TestContext.Current.CancellationToken);
        Assert.Contains("omitted", summary);
        Assert.Contains("Updates", summary);
    }

    [Fact]
    public void QualifiedNamesReserveCollectionOverloads()
    {
        var input = Compile("""
            using System.Collections.Generic;
            public record Value(int Id);
            public record V1_OrderList(int Count);
            public class Orders : Profile
            {
                public Orders()
                {
                    CreateMap<Value, V1.Order>();
                    CreateMap<Value, V2.Order>();
                    CreateMap<List<Value>, V1_OrderList>();
                }
            }
            """).AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
                namespace V1 { public record Order(int Id); }
                namespace V2 { public record Order(int Id); }
                """, cancellationToken: TestContext.Current.CancellationToken));
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        Assert.Empty(output.GetDiagnostics(TestContext.Current.CancellationToken)
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error));
    }

    [Fact]
    public void SameNamesKeepSeparateMemberTablesErrorsAndProjections()
    {
        var input = Compile("""
            using System.Linq;
            public record Value(int Id);
            public record Change(PatchValue<int> Id);
            public record Box<T>(int Id);
            public record Raw<T>(string Id);
            public record Dto(int Id);
            public class Orders : Profile
            {
                public Orders()
                {
                    CreateMap<Value, V1.Order>().EnableProjection();
                    CreateMap<Value, V2.Order>().EnableProjection();
                    CreateMap<Change, V1.Order>().EnablePatch();
                    CreateMap<Change, V2.Order>().EnablePatch();
                    CreateMap<Value, Box<int>>();
                    CreateMap<Value, Box<string>>();
                    CreateMap<Box<int>, Dto>().EnableProjection();
                    CreateMap<Box<string>, Dto>().EnableProjection();
                    CreateMap<Raw<int>, Dto>().ForMember(d => d.Id, o => o.TryParseFrom(s => s.Id, "int.id")).EnableTryMap();
                    CreateMap<Raw<string>, Dto>().ForMember(d => d.Id, o => o.TryParseFrom(s => s.Id, "string.id")).EnableTryMap();
                }
            }
            public static class Probe
            {
                public static bool Check()
                {
                    var mapper = AppZenMapper.Default;
                    var values = new[] { new Value(11) };
                    V1.Order one = values.Select(OrdersMaps.MapToV1_Order).Single();
                    V2.Order two = mapper.Map<Value[], V2.Order[]>(values)[0];
                    if (one.Id != 11 || two.Id != 11) return false;
                    var change = new Change(17);
                    if (!OrdersMaps.PatchV1_Order(change, one).Contains(V1_OrderMembers.Id) ||
                        !mapper.Patch(change, two).Contains(V2_OrderMembers.Id) || one.Id != 17 || two.Id != 17) return false;
                    var left = mapper.Map<Value, Box<int>>(values[0]);
                    var right = mapper.Map<Value, Box<string>>(new Value(12));
                    return mapper.ProjectTo<Box<int>, Dto>(new[] { left }.AsQueryable()).Single().Id == 11 &&
                        mapper.ProjectTo<Box<string>, Dto>(new[] { right }.AsQueryable()).Single().Id == 12 &&
                        OrdersMaps.TryMapToDto(new Raw<int>("x")).GetError(0).ErrorCode == "int.id" &&
                        OrdersMaps.TryMapToDto(new Raw<string>("x")).GetError(0).ErrorCode == "string.id";
                }
            }
            """).AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
                namespace V1 { public class Order { public int Id { get; set; } } }
                namespace V2 { public class Order { public int Id { get; set; } } }
                """, cancellationToken: TestContext.Current.CancellationToken));
        Driver().RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        Assert.Empty(diagnostics);
        using var stream = new MemoryStream();
        var result = output.Emit(stream, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var assembly = System.Reflection.Assembly.Load(stream.ToArray());
        Assert.True((bool)assembly.GetType("Demo.Probe")!.GetMethod("Check")!.Invoke(null, null)!);
    }
}
