using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using ZenMapper.SourceGenerator;

namespace ZenMapper.CodeFixes.Tests;

public sealed class CodeFixTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p)).ToArray();

    [Fact]
    public async Task MigrateProfilesAndCompileWithoutAutoMapper()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Order { public int Id { get; set; } public string? Name { get; set; } }
            public class OrderDto { public int Number { get; set; } public string Name { get; set; } = ""; public int Skip { get; set; } }
            public class Id { public int Value { get; set; } }
            public class Key { public int Code { get; set; } }
            public class OrderProfile : Profile
            {
                public OrderProfile()
                {
                    CreateMap<Order, OrderDto>()
                        .ForMember(d => d.Number, o => o.MapFrom(s => s.Id))
                        .ForMember(d => d.Name, o => { o.MapFrom(s => s.Name); o.NullSubstitute("anonymous"); })
                        .ForMember(d => d.Skip, o => o.Ignore());
                }
            }
            public class KeyProfile : AutoMapper.Profile
            {
                public KeyProfile()
                {
                    CreateMap<Id, Key>().ForMember(d => d.Code, o => o.MapFrom(s => s.Value)).ReverseMap();
                }
            }
            """);
        var diagnostics = await Analyze(document);
        Assert.Equal(["ZMAP0013", "ZMAP0013"], diagnostics.Select(d => d.Id));
        var migrated = await Apply(document, new AutoMapperProfileMigrationCodeFixProvider(), diagnostics, all: true);
        var text = (await migrated.GetTextAsync(Token)).ToString();
        Assert.Contains("using ZenMapper;", text);
        Assert.DoesNotContain("AutoMapper", text);
        Assert.Contains("o.NullSubstitute(\"anonymous\")", text);
        Assert.Contains("o.MapFrom(s => s.Value)).ReverseMap()", text);
        var project = migrated.Project.WithMetadataReferences(References.Where(r => Path.GetFileName(r.Display) != "AutoMapper.dll"));
        var consumer = project.GetDocument(document.Id)!;
        Assert.Empty(await Analyze(consumer, expectMaps: true));
    }

    [Fact]
    public async Task MigrateHooksInheritanceFactoriesAndConditionsWithoutAutoMapper()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Item { public int Id { get; set; } }
            public class Extra : Item { }
            public class Dto { public int Number { get; set; } }
            public class ExtraDto : Dto { }
            public record Receipt(int Number);
            public record Key(int Value);
            public class Orders : Profile
            {
                public Orders()
                {
                    CreateMap<Item, Dto>()
                        .Include<Extra, ExtraDto>()
                        .ConstructUsing(s => new Dto())
                        .BeforeMap((s, d) => { d.Number = -1; })
                        .ForMember(d => d.Number, o =>
                        {
                            o.PreCondition(s => s.Id != 0);
                            o.MapFrom(s => s.Id);
                            o.Condition(s => s.Id > 0);
                        })
                        .AfterMap((s, d) => d.Number++);

                    CreateMap<Item, Receipt>().ForCtorParam(nameof(Receipt.Number), o => o.MapFrom(s => s.Id));
                    CreateMap<Extra, ExtraDto>().IncludeBase<Item, Dto>();
                }
            }
            public class ExtraOrders : Profile
            {
                public ExtraOrders()
                {
                    CreateMap<Item, Key>().ConvertUsing(s => new Key(s.Id));
                }
            }
            """);
        var diagnostics = await Analyze(document);
        var migrated = await Apply(document, new AutoMapperProfileMigrationCodeFixProvider(), diagnostics, all: true);
        var project = migrated.Project.WithMetadataReferences(References.Where(r => Path.GetFileName(r.Display) != "AutoMapper.dll"));
        Assert.Empty(await Analyze(project.GetDocument(document.Id)!, expectMaps: true));
    }

    [Fact]
    public async Task IgnoreBatchAppendsEachMissingPropertyOnceBeforeReverseMap()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using ZenMapper;
            public class Order { public int Id { get; set; } }
            public class Dto
            {
                public int Id { get; set; }
                public int Kind { get; set; }
                public string? @event { get; set; }
            }
            public class Detail { public int Id { get; set; } public int Note { get; set; } }
            public class ProfileA : Profile
            {
                public ProfileA()
                {
                    CreateMap<Order, Dto>().ReverseMap();
                    CreateMap<Order, Detail>();
                }
            }
            """);
        var diagnostics = await Analyze(document);
        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("ZMAP0001", d.Id));
        var changed = await Apply(document, new UnmappedMemberIgnoreCodeFixProvider(), diagnostics, all: true);
        var text = (await changed.GetTextAsync(Token)).ToString();
        Assert.Contains("d => d.Kind", text);
        Assert.Contains("d => d.@event", text);
        Assert.Contains("d => d.Note", text);
        Assert.Empty(await Analyze(changed, expectMaps: true));
    }

    [Fact]
    public async Task IgnoreBatchLeavesRequiredBindingsForTheAuthor()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using ZenMapper;
            public class Source { public int Id { get; set; } }
            public class Dto
            {
                public int Id { get; set; }
                public required int Amount { get; set; }
                public int Extra { get; set; }
            }
            public class Sales : Profile
            {
                public Sales() => CreateMap<Source, Dto>();
            }
            """);
        var diagnostics = await Analyze(document);
        var provider = new UnmappedMemberIgnoreCodeFixProvider();
        var required = Assert.Single(diagnostics, d => !d.Properties.ContainsKey("Member"));
        Assert.Empty(await Actions(document, provider, required));
        var changed = await Apply(document, provider, diagnostics, all: true);
        var remaining = Assert.Single(await Analyze(changed));
        Assert.Equal("ZMAP0001", remaining.Id);
        Assert.Contains("Amount", remaining.GetMessage());
        Assert.DoesNotContain("d.Amount", (await changed.GetTextAsync(Token)).ToString());
    }

    [Fact]
    public async Task ExistingImportsStayUnambiguous()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            using ZenMapper;
            public class Source { public int Id { get; set; } }
            public class Dto { public int Id { get; set; } }
            public class Sales : AutoMapper.Profile
            {
                public Sales() => CreateMap<Source, Dto>();
            }
            public class Service(ZenMapper.IMapper mapper)
            {
                public Dto Map(Source source) => mapper.Map<Source, Dto>(source);
            }
            """);
        var options = document.Project.ParseOptions!.WithDocumentationMode(DocumentationMode.None);
        document = document.Project.WithParseOptions(options).GetDocument(document.Id)!;
        var changed = await Apply(document, new AutoMapperProfileMigrationCodeFixProvider(), await Analyze(document));
        Assert.Equal(options, changed.Project.ParseOptions);
        Assert.DoesNotContain("AutoMapper", (await changed.GetTextAsync(Token)).ToString());
        Assert.Empty(await Analyze(changed, expectMaps: true));
    }

    [Fact]
    public async Task MigratingANoninvertibleExpressionSurfacesReverseMappingDiagnostic()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Sale { public int Price { get; set; } public int Units { get; set; } }
            public class Receipt { public int Total { get; set; } }
            public class Sales : Profile
            {
                public Sales() => CreateMap<Sale, Receipt>().ForMember(d => d.Total, o => o.MapFrom(s => s.Price * s.Units)).ReverseMap();
            }
            """);
        var migrated = await Apply(document, new AutoMapperProfileMigrationCodeFixProvider(), await Analyze(document));
        var diagnostics = await Analyze(migrated);
        Assert.NotEmpty(diagnostics);
        Assert.All(diagnostics, d => Assert.Equal("ZMAP0005", d.Id));
    }

    [Fact]
    public async Task MigrationSkipsProfilesThatStillDependOnTheOriginalBaseClass()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Item { public int Id { get; set; } }
            public class Safe : Profile { public Safe() => CreateMap<Item, Item>(); }
            public class Review : Profile
            {
                public Review() => CreateMap<Item, Item>().AfterMap((s, d) => d.Id++);
                public string Name => ProfileName;
            }
            """);
        var diagnostics = (await Analyze(document)).OrderBy(d => d.Location.SourceSpan.Start).ToImmutableArray();
        var provider = new AutoMapperProfileMigrationCodeFixProvider();
        Assert.Empty(await Actions(document, provider, diagnostics[1]));
        var migrated = await Apply(document, provider, diagnostics, all: true);
        var text = (await migrated.GetTextAsync(Token)).ToString();
        Assert.Contains("Safe : global::ZenMapper.Profile", text);
        Assert.Contains("Review : Profile", text);
        Assert.Equal("ZMAP0013", Assert.Single(await Analyze(migrated, expectMaps: true)).Id);
    }

    [Fact]
    public async Task MixedDocumentKeepsExistingAutoMapperBindings()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public record Service(IMapper Mapper);
            public class Item { public int Id { get; set; } }
            public class Portable : Profile { public Portable() { CreateMap<Item, Item>(); } }
            public class Manual : Profile
            {
                public Manual() { CreateMap<Item, Item>().AfterMap((source, target, context) => target.Id++); }
            }
            """);
        var diagnostics = await Analyze(document);
        var provider = new AutoMapperProfileMigrationCodeFixProvider();
        var manual = Assert.Single(diagnostics, d => d.Properties.ContainsKey("Manual"));
        Assert.Empty(await Actions(document, provider, manual));
        var migrated = await Apply(document, provider, diagnostics, all: true);
        var text = (await migrated.GetTextAsync(Token)).ToString();
        Assert.Contains("using AutoMapper;", text);
        Assert.Contains("Portable : global::ZenMapper.Profile", text);
        Assert.Contains("Manual : Profile", text);
        Assert.Equal("ZMAP0013", Assert.Single(await Analyze(migrated)).Id);
    }

    [Theory]
    [InlineData("if (System.Environment.UserInteractive) CreateMap<int, int>();")]
    [InlineData("CreateMap(typeof(int), typeof(int));")]
    public async Task RuntimeConfigurationRequiresAComposition(string statement)
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, $$"""
            public class DynamicProfile : AutoMapper.Profile
            {
                public DynamicProfile() { {{statement}} }
            }
            """);
        var diagnostic = Assert.Single(await Analyze(document));
        Assert.Equal("ZMAP0002", diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("ZenMapperComposition", diagnostic.GetMessage());
    }

    [Theory]
    [InlineData("o => o.NullSubstitute(42)")]
    [InlineData("o => o.MapFrom(\"Name\")")]
    [InlineData("o => o.MapFrom((source, destination) => source.Name)")]
    [InlineData("o => o.PreCondition((AutoMapper.ResolutionContext ctx) => ctx.Items.Count != 0)")]
    [InlineData("o => o.Condition((s, d) => s.Name != d.Name)")]
    [InlineData("o => o.Condition(s => { return s.Name != null; })")]
    public async Task IncompatibleOptionsStayManual(string options)
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, $$"""
            public class Item { public string Name { get; set; } = ""; }
            public class Review : AutoMapper.Profile
            {
                public Review() => CreateMap<Item, Item>().ForMember(d => d.Name, {{options}});
            }
            """);
        var diagnostic = Assert.Single(await Analyze(document));
        Assert.Equal("ZMAP0013", diagnostic.Id);
        Assert.Empty(await Actions(document, new AutoMapperProfileMigrationCodeFixProvider(), diagnostic));
    }

    [Fact]
    public async Task IncompatibleChainStepsAndCapturedFactoriesStayManual()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Item { public int Id { get; set; } }
            public class Child : Item { }
            public class A : Profile { public A() => CreateMap<Item, Item>().Include(typeof(Child), typeof(Child)); }
            public class B : Profile { public B() => CreateMap<Item, Item>().ConstructUsing((s, ctx) => new Item()); }
            public class C : Profile { public C() => CreateMap<Item, Item>().ConvertUsing((s, d) => s); }
            public class D : Profile { public D() => CreateMap<Item, Item>().ForCtorParam("Id", o => o.MapFrom("Id")); }
            public class E : Profile { public E() => CreateMap<Item, Item>().ReverseMap().AfterMap((s, d) => d.Id++); }
            public class F : Profile
            {
                private readonly Item existing = new();
                public F() => CreateMap<Item, Item>().ConstructUsing(s => existing);
            }
            public class G : Profile { public G() => CreateMap<Item, Item>().BeforeMap((s, d) => { if (s.Id == 0) return; }); }
            public class H : Profile { public H() => CreateMap<Item, Item>().ForCtorParam("Absent", o => o.MapFrom(s => s.Id)); }
            """);
        var diagnostics = await Analyze(document);
        Assert.Equal(8, diagnostics.Length);
        foreach (var diagnostic in diagnostics)
        {
            Assert.Equal("ZMAP0013", diagnostic.Id);
            Assert.Empty(await Actions(document, new AutoMapperProfileMigrationCodeFixProvider(), diagnostic));
        }
    }

    [Fact]
    public async Task MigrationChecksGeneratedCodeAccessibility()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Item { public int Id { get; set; } }
            public class Dto { public int Id { get; set; } }
            public class Orders : Profile
            {
                private static void Finish(Item s, Dto d) => d.Id = s.Id;
                public Orders() => CreateMap<Item, Dto>().AfterMap((s, d) => Finish(s, d));
            }
            public class Nested : Profile
            {
                private static class Factory { public static Dto Create() => new(); }
                public Nested() => CreateMap<Item, Dto>().ConstructUsing(s => Factory.Create());
            }
            public class HiddenType : Profile
            {
                private class Input : Item { }
                public HiddenType() => CreateMap<Input, Dto>();
            }
            public class Rule : Profile
            {
                private static int Limit => 42;
                public Rule() => CreateMap<Item, Dto>().ForMember(d => d.Id, o => o.Condition(s => s.Id < Limit));
            }
            public class Fallback : Profile
            {
                private static readonly int Missing = 42;
                public Fallback() => CreateMap<Item, Dto>().ForMember(d => d.Id, o => o.NullSubstitute(Missing));
            }
            public class RestrictedRead : Profile
            {
                public static int Mask { private get; set; }
                public RestrictedRead() => CreateMap<Item, Dto>().AfterMap((s, d) => d.Id = Mask);
            }
            public class RestrictedWrite : Profile
            {
                public static int Counter { get; private set; }
                public RestrictedWrite() => CreateMap<Item, Dto>().AfterMap((s, d) => Counter++);
            }
            public class Shared : Profile
            {
                public static int Mask { get; private set; }
                public static void Start(Item s, Dto d) => d.Id = s.Id;
                internal static void Finish(Item s, Dto d) => d.Id++;
                public Shared() => CreateMap<Item, Dto>().BeforeMap((s, d) => Start(s, d))
                    .AfterMap((s, d) => { Finish(s, d); d.Id += Mask; });
            }
            """);
        var diagnostics = await Analyze(document);
        var provider = new AutoMapperProfileMigrationCodeFixProvider();
        var manual = diagnostics.Where(d => d.Properties.ContainsKey("Manual")).ToArray();
        Assert.Equal(7, manual.Length);
        foreach (var diagnostic in manual)
            Assert.Empty(await Actions(document, provider, diagnostic));
        var migrated = await Apply(document, provider, diagnostics, all: true);
        Assert.Contains("Shared : global::ZenMapper.Profile", (await migrated.GetTextAsync(Token)).ToString());
        Assert.Equal(7, (await Analyze(migrated, expectMaps: true)).Length);
    }

    [Fact]
    public async Task CapturedProfileStateHasNoAutomaticMigration()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using AutoMapper;
            public class Item { public string Name { get; set; } = ""; }
            public class Review : Profile
            {
                private readonly string prefix = System.Environment.MachineName;
                public Review() => CreateMap<Item, Item>().ForMember(d => d.Name, o => o.MapFrom(s => prefix + s.Name));
            }
            """);
        var diagnostic = Assert.Single(await Analyze(document));
        Assert.Equal("ZMAP0013", diagnostic.Id);
        Assert.Empty(await Actions(document, new AutoMapperProfileMigrationCodeFixProvider(), diagnostic));
    }

    [Fact]
    public async Task EnableTryMapAtTheFailingParseRule()
    {
        using var workspace = new AdhocWorkspace();
        var document = WithGenerator(CreateDocument(workspace, """
            using ZenMapper;
            public record Item(string Text);
            public class Dto { public int Id { get; set; } }
            public class Orders : Profile
            {
                public Orders() => CreateMap<Item, Dto>().ForMember(d => d.Id, o => o.TryParseFrom(s => s.Text));
            }
            public class Api
            {
                public void Run(IMapper mapper, Item source) => mapper.TryMap<Item, Dto>(source);
            }
            """));
        var diagnostic = Assert.Single(await Analyze(document));
        Assert.Equal("ZMAP0002", diagnostic.Id);
        var changed = await Apply(document, new EnableMappingCodeFixProvider(), [diagnostic]);
        Assert.Contains("o.TryParseFrom(s => s.Text)).EnableTryMap();", (await changed.GetTextAsync(Token)).ToString());
        Assert.Empty(await AnalyzeGenerated(changed));
    }

    [Theory]
    [InlineData("CreateMap<Item, Dto>().ForMember(d => d.Id, o => o.TryParseFrom(s => s.Text)).AfterMap((s, d) => d.Id++);")]
    [InlineData("if (System.Environment.UserInteractive) CreateMap<Item, Dto>();")]
    public async Task UnsupportedProfilesDoNotSuggestTryMap(string statement)
    {
        using var workspace = new AdhocWorkspace();
        var document = WithGenerator(CreateDocument(workspace, $$"""
            using ZenMapper;
            public record Item(string Text);
            public class Dto { public int Id { get; set; } }
            public class Orders : Profile { public Orders() { {{statement}} } }
            """));
        var diagnostic = Assert.Single(await Analyze(document));
        Assert.Equal("ZMAP0002", diagnostic.Id);
        Assert.Empty(await Actions(document, new EnableMappingCodeFixProvider(), diagnostic));
    }

    [Fact]
    public async Task EnableProjectionInTheRequestedCompositionAcrossDocuments()
    {
        using var workspace = new AdhocWorkspace();
        var profile = WithGenerator(CreateDocument(workspace, """
            using ZenMapper;
            public class Item { public int Id { get; set; } }
            public class Dto { public int Id { get; set; } }
            public class First : Profile { public First() => CreateMap<Item, Dto>(); }
            public class Second : Profile { public Second() => CreateMap<Item, Dto>().ReverseMap(); }
            [ZenMapperComposition(typeof(First))] public sealed partial class One;
            [ZenMapperComposition(typeof(Second))] public sealed partial class Two;
            """));
        var use = profile.Project.AddDocument("Use.cs", """
            public class Api
            {
                public void Run(System.Linq.IQueryable<Item> source) => Two.Default.ProjectTo<Item, Dto>(source);
            }
            """, filePath: "Use.cs");
        var diagnostic = Assert.Single(await AnalyzeGenerated(use));
        Assert.Equal("ZMAP0007", diagnostic.Id);
        var changed = await Apply(use, new EnableMappingCodeFixProvider(), [diagnostic]);
        var text = (await changed.Project.GetDocument(profile.Id)!.GetTextAsync(Token)).ToString();
        Assert.Contains("First() => CreateMap<Item, Dto>();", text);
        Assert.Contains("Second() => CreateMap<Item, Dto>().EnableProjection().ReverseMap();", text);
        Assert.Empty(await AnalyzeGenerated(changed));
    }

    [Theory]
    [InlineData("TryMap", "EnableTryMap", "int", "ZMAP0003", "source")]
    [InlineData("Patch", "EnablePatch", "PatchValue<int>", "ZMAP0008", "source, destination")]
    public async Task EnableMissingRouteOnLocalProfile(string operation, string option, string type, string id, string arguments)
    {
        using var workspace = new AdhocWorkspace();
        var document = WithGenerator(CreateDocument(workspace, $$"""
            using ZenMapper;
            namespace Demo;
            public class Item { public {{type}} Id { get; set; } }
            public class Dto { public int Id { get; set; } }
            public class P : Profile
            {
                public P()
                {
                    CreateMap<Item, Dto>().ForMember(d => d.Id, o => o.MapFrom(s => s.Id));
                }
            }
            public class Api
            {
                public void Run(IMapper mapper, Item source, Dto destination) =>
                    mapper.{{operation}}<Item, Dto>({{arguments}});
            }
            """));
        var diagnostic = Assert.Single(await AnalyzeGenerated(document));
        Assert.Equal(id, diagnostic.Id);
        var changed = await Apply(document, new EnableMappingCodeFixProvider(), [diagnostic]);
        Assert.Contains($"o.MapFrom(s => s.Id)).{option}();", (await changed.GetTextAsync(Token)).ToString());
        Assert.Empty(await AnalyzeGenerated(changed));
    }

    [Fact]
    public async Task AmbiguousMissingAndIncompatibleRoutesOfferNoAction()
    {
        using var workspace = new AdhocWorkspace();
        var document = WithGenerator(CreateDocument(workspace, """
            using ZenMapper;
            public class Item { public int Id { get; set; } }
            public class Dto { public int Id { get; set; } }
            public record Immutable(int Id);
            public class First : Profile
            {
                public First()
                {
                    CreateMap<Item, Dto>().AfterMap((s, d) => d.Id++);
                    CreateMap<Item, Immutable>();
                }
            }
            public class Second : Profile { public Second() => CreateMap<Item, Dto>(); }
            [ZenMapperComposition(typeof(First))] public sealed partial class One;
            [ZenMapperComposition(typeof(Second))] public sealed partial class Two;
            public class Api
            {
                public void Run(IMapper mapper, Item source, Dto destination, System.Linq.IQueryable<Item> query)
                {
                    mapper.TryMap<Item, Dto>(source);
                    mapper.Map<Dto, Item>(destination);
                    mapper.MapInto(source, new Immutable(0));
                    mapper.Patch(source, new Immutable(0));
                    One.Default.ProjectTo<Item, Dto>(query);
                    One.Default.TryMap<Item, Dto>(source);
                    One.Default.Patch(source, destination);
                }
            }
            """));
        var diagnostics = await AnalyzeGenerated(document);
        Assert.Equal(7, diagnostics.Length);
        foreach (var diagnostic in diagnostics)
            Assert.Empty(await Actions(document, new EnableMappingCodeFixProvider(), diagnostic));
    }

    [Fact]
    public async Task TypedActionRecognizesTheGeneratedMapperImplementation()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            using ZenMapper;
            public readonly record struct Source(int Id);
            public readonly record struct Dto(int Id);
            public class Sales : Profile { public Sales() => CreateMap<Source, Dto>(); }
            public static class Api
            {
                public static Dto Map(Source source) => AppZenMapper.Default.Map<Dto>(source);
            }
            """);
        var diagnostics = await Analyze(document, expectMaps: true);
        Assert.Equal("ZMAP0014", Assert.Single(diagnostics).Id);
        var changed = await Apply(document, new PreferTypedMapCodeFixProvider(), diagnostics);
        Assert.Empty(await Analyze(changed, expectMaps: true));
    }

    [Fact]
    public async Task TypedBatchChangesOnlyKnownZenMapperSources()
    {
        using var workspace = new AdhocWorkspace();
        var document = CreateDocument(workspace, """
            namespace Domain { public readonly record struct Order(int Id); }
            public sealed class OtherMapper
            {
                public T Map<T>(object source) => default!;
                public void Run(ZenMapper.IMapper mapper, Domain.Order order, object value)
                {
                    _ = mapper.Map<string>(order);
                    _ = mapper.Map<string>(source: 42);
                    _ = mapper.Map<string>(value);
                    _ = mapper.Map<string>(new { value });
                    _ = mapper.Map<string>(new[] { new { value } });
                    _ = this.Map<string>(order);
                    _ = mapper?.Map<string>(order);
                }
            }
            """);
        var diagnostics = await Analyze(document);
        Assert.Equal(3, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("ZMAP0014", d.Id));
        var changed = await Apply(document, new PreferTypedMapCodeFixProvider(), diagnostics, all: true);
        var text = (await changed.GetTextAsync(Token)).ToString();
        Assert.Contains("mapper.Map<Domain.Order, string>(order)", text);
        Assert.Contains("mapper.Map<int, string>(source: 42)", text);
        Assert.Contains("mapper?.Map<Domain.Order, string>(order)", text);
        Assert.Contains("mapper.Map<string>(value)", text);
        Assert.Contains("this.Map<string>(order)", text);
        Assert.Empty(await Analyze(changed));
    }

    private static Document CreateDocument(AdhocWorkspace workspace, string code) =>
        workspace.AddProject("Consumer", LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable))
            .WithMetadataReferences(References)
            .AddDocument("Consumer.cs", SourceText.From(code), filePath: "Consumer.cs");

    private static Document WithGenerator(Document document) => document.Project
        .AddAnalyzerReference(new AnalyzerFileReference(typeof(ZenMapperIncrementalGenerator).Assembly.Location, new Loader()))
        .GetDocument(document.Id)!;

    private sealed class Loader : IAnalyzerAssemblyLoader
    {
        public void AddDependencyLocation(string fullPath) { }
        public System.Reflection.Assembly LoadFromPath(string fullPath) => System.Reflection.Assembly.LoadFrom(fullPath);
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeGenerated(Document document)
    {
        var output = (await document.Project.GetCompilationAsync(Token))!;
        Assert.Empty(output.Emit(Stream.Null, cancellationToken: Token).Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        return await output.WithAnalyzers([new MappingCallAnalyzer()]).GetAnalyzerDiagnosticsAsync(Token);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(Document document, bool expectMaps = false)
    {
        var compilation = (await document.Project.GetCompilationAsync(Token))!;
        var driver = CSharpGeneratorDriver.Create(new ZenMapperIncrementalGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics, Token);
        if (expectMaps) Assert.True(output.SyntaxTrees.Count() > compilation.SyntaxTrees.Count());
        var emission = output.Emit(Stream.Null, cancellationToken: Token);
        Assert.Empty(emission.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning));
        var analyzers = output.WithAnalyzers([new MigrationAnalyzer(), new MappingCallAnalyzer()]);
        return diagnostics.AddRange(await analyzers.GetAnalyzerDiagnosticsAsync(Token));
    }

    private static async Task<List<CodeAction>> Actions(Document document, CodeFixProvider provider, Diagnostic diagnostic)
    {
        var actions = new List<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), Token));
        return actions;
    }

    private static async Task<Document> Apply(Document document, CodeFixProvider provider,
        ImmutableArray<Diagnostic> diagnostics, bool all = false)
    {
        var diagnostic = diagnostics.First(d => !d.Properties.ContainsKey("Manual") &&
            (d.Id != "ZMAP0001" || d.Properties.ContainsKey("Member")));
        var action = Assert.Single(await Actions(document, provider, diagnostic));
        if (all)
        {
            var context = new FixAllContext(document, provider, FixAllScope.Document, action.EquivalenceKey,
                provider.FixableDiagnosticIds, new DocumentDiagnostics(diagnostics), Token);
            action = await provider.GetFixAllProvider()!.GetFixAsync(context);
            Assert.NotNull(action);
        }
        var changes = Assert.Single((await action.GetOperationsAsync(Token)).OfType<ApplyChangesOperation>());
        return changes.ChangedSolution.GetDocument(document.Id)!;
    }

    private sealed class DocumentDiagnostics(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document,
            CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project,
            CancellationToken cancellationToken) => Task.FromResult(Enumerable.Empty<Diagnostic>());

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project,
            CancellationToken cancellationToken) => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
    }
}
