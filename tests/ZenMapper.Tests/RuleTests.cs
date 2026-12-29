namespace ZenMapper.Tests;

public sealed record Description(string? Text);
public sealed record TextView<T>(string? Text);
public sealed record External(string Code, Description Info);
public sealed class ExternalView
{
    public string Alias { get; set; } = "";
    public string? InfoText { get; set; }
}

public class Animal
{
    public string Name { get; set; } = "";
}

public class Cat : Animal
{
    public int Lives { get; set; }
}

public class AnimalDto
{
    public string Label { get; set; } = "";
}

public sealed class CatDto : AnimalDto
{
    public int Lives { get; set; }
}

public record Edit(string Amount, PatchValue<string> Text);
public class Mutable
{
    public int Amount { get; set; }
    public string? Text { get; set; }
}

public sealed class Observed
{
    public int Reads { get; private set; }
    public int Read() => ++Reads;
    public bool Active { get; set; }
}

public sealed record ObservedView
{
    public int Value { get; set; }
}

public sealed record RawPart(string Code);
public sealed record Part(int Code);
public sealed record CompositeEdit(PatchValue<int> Marker, RawPart? Part, string Version);
public sealed class Composite
{
    public int Marker { get; set; }
    public Part? Part { get; set; }
    public int Version { get; set; }
}

public sealed record Renamed(string Title);

public sealed class RequiredValue(int value)
{
    public required int Value { get; init; } = value;
}

public sealed record CatOwner(Cat Pet);
public sealed record OwnerView(Animal Pet);
public sealed record NewPet(PatchValue<Cat> Pet);
public sealed class PetView
{
    public CatDto? Pet { get; set; }
}

public sealed class Row
{
    public int Id { get; set; }
    public string? Code { get; set; }
}

public sealed class RowDto
{
    public RowDto() { }

    public RowDto(int id, string? code)
    {
        this.Id = id;
        this.Code = code;
    }

    public int Id { get; set; }
    public string? Code { get; set; }
}

public sealed class RowEnvelope(Row? row)
{
    public int Reads { get; private set; }
    public Row? Item
    {
        get { Reads++; return row; }
    }
}

public sealed class EnvelopeDto
{
    public int Writes { get; private set; }
    public RowDto? Item
    {
        get;
        set { Writes++; field = value; }
    }
    public string? ItemCode
    {
        get;
        set { Writes++; field = value; }
    }
}

public sealed class RuleProfile : Profile
{
    public RuleProfile()
    {
        CreateMap<Description, TextView<int>>().EnableProjection();
        CreateMap<Description, TextView<string>>().EnableProjection();
        CreateMap<Description, Renamed>().ForCtorParam("title", o => o.MapFrom(s => s.Text ?? "Empty"));
        CreateMap<External, ExternalView>()
            .ForMember(d => d.Alias, o => o.MapFrom(s => s.Code))
            .ReverseMap();
        CreateMap<Row, RowDto>();
        CreateMap<RowEnvelope, EnvelopeDto>().ConstructUsing(static _ => new EnvelopeDto());
        CreateMap<Observed, RequiredValue>().ForMember(d => d.Value, o => o.MapFrom(s => s.Read()));
        CreateMap<Cat, Animal>();
        CreateMap<CatOwner, OwnerView>();
        CreateMap<NewPet, PetView>().EnablePatch();
        CreateMap<Animal, AnimalDto>()
            .ForMember(d => d.Label, o => o.MapFrom(a => a.Name))
            .Include<Cat, CatDto>();
        CreateMap<Cat, CatDto>().IncludeBase<Animal, AnimalDto>();
        CreateMap<RawPart, Part>().EnableTryMap();
        CreateMap<CompositeEdit, Composite>().EnablePatch().EnableTryMap();
        CreateMap<Edit, Mutable>().EnableTryMap().EnablePatch();
        CreateMap<Observed, ObservedView>()
            .BeforeMap((s, d) => d.Value = 10)
            .ForMember(d => d.Value, o =>
            {
                o.PreCondition(s => s.Active);
                o.MapFrom(s => s.Read());
                o.Condition((s, d, v) => v < d.Value);
            })
            .AfterMap((s, d) => d.Value++);
    }
}

public class RuleTests
{
    [Fact]
    public void AuditKeepsEachHeaderWithItsMapping()
    {
        var plan = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ZenMapperPlan.md"));
        var sections = plan.ReplaceLineEndings("\n").Split("\n## ").Skip(1).ToArray();
        Assert.True(sections.Length > 1);
        var aliases = sections.Where(s => s.Contains("RuleProfileMaps.MapTo", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, aliases.Length);
        Assert.All(aliases, s => Assert.Contains("Projection", s.Split('\n')[0]));
        Assert.All(sections, section =>
        {
            Assert.StartsWith("| Target Member | Bit |", section.Split('\n')[1]);
            Assert.Single(section.Split('\n'), row => row.StartsWith("| Target Member |", StringComparison.Ordinal));
        });
        Assert.Contains("| Cart.Coupon | 2 | Direct | source.Coupon | Skip omitted", plan);
        Assert.Contains("Map, MapInto, Patch, TryMap", plan);
    }

    [Fact]
    public void InverseReconstructsRenamedAndFlattenedMembers()
    {
        Assert.Equal("Empty", RuleProfileMaps.MapToRenamed(new(null)).Title);
        var input = new External("A", new("B"));
        var dto = RuleProfileMaps.MapToExternalView(input);
        Assert.Equal("B", dto.InfoText);
        Assert.Equal("A", dto.Alias);
        Assert.Equal(input, RuleProfileMaps.MapToExternal(dto));
    }

    [Fact]
    public void DerivedDispatchInheritsExplicitRules()
    {
        Animal input = new Cat { Lives = 9, Name = "Mini" };
        var cat = Assert.IsType<CatDto>(AppZenMapper.Default.Map<Animal, AnimalDto>(input));
        Assert.Equal(("Mini", 9), (cat.Label, cat.Lives));
    }

    [Fact]
    public void NullablePathsEvaluateOncePerBindingAndClearExistingValues()
    {
        var source = new RowEnvelope(new Row { Id = 4, Code = "present" });
        var view = RuleProfileMaps.MapToEnvelopeDto(source);
        Assert.Equal((2, 2, 4, "present"), (source.Reads, view.Writes, view.Item!.Id, view.ItemCode));

        var empty = new RowEnvelope(null);
        RuleProfileMaps.MapIntoEnvelopeDto(empty, view);
        Assert.Equal((2, 4), (empty.Reads, view.Writes));
        Assert.Null(view.Item);
        Assert.Null(view.ItemCode);
    }

    [Fact]
    public void PlainListsPreserveOrderAndCreateIndependentElements()
    {
        var row = new Row { Id = 1, Code = "repeated" };
        var items = RuleProfileMaps.MapToRowDtoList([row, new Row { Id = 2 }, row]);
        Assert.Equal([(1, "repeated"), (2, (string?)null), (1, "repeated")], items.Select(x => (x.Id, x.Code)));
        Assert.NotSame(items[0], items[2]);
        Assert.Empty(RuleProfileMaps.MapToRowDtoList([]));
        Assert.Throws<ArgumentNullException>("source", () => RuleProfileMaps.MapToRowDtoList([row, null!, row]));
    }

    [Fact]
    public void NullSourceFailsBeforeHooksOrCollectionAccess()
    {
        var target = new ObservedView { Value = 7 };
        Assert.Throws<ArgumentNullException>("source", () => RuleProfileMaps.MapIntoObservedView(null!, target));
        Assert.Equal(7, target.Value);
        Assert.Throws<ArgumentNullException>("source", () => RuleProfileMaps.MapIntoObservedView(null!, null!));
        Assert.Throws<ArgumentNullException>("source", () => RuleProfileMaps.MapToObservedViewList(null!));
    }

    [Fact]
    public void NullDestinationFailsBeforeHooksOrConversion()
    {
        var source = new Observed { Active = true };
        Assert.Throws<ArgumentNullException>("destination", () => RuleProfileMaps.MapIntoObservedView(source, null!));
        Assert.Equal(0, source.Reads);
        Assert.Throws<ArgumentNullException>("destination", () => RuleProfileMaps.PatchMutable(new Edit("invalid", default), null!));
    }

    [Fact]
    public void HooksSurroundSingleEvaluationAndRespectPreconditions()
    {
        Func<Observed, ObservedView> create = RuleProfileMaps.MapToObservedView;
        Action<Observed, ObservedView> update = RuleProfileMaps.MapIntoObservedView;
        var input = new Observed();
        var view = create(input);
        var second = RuleProfileMaps.MapToObservedView(in input);
        Assert.Equal((11, 11, 0), (view.Value, second.Value, input.Reads));
        input.Active = true;
        update(input, view);
        RuleProfileMaps.MapIntoObservedView(in input, second);
        Assert.Equal((2, 3, 2), (view.Value, second.Value, input.Reads));
    }

    [Fact]
    public void ARequiredPropertyAndConstructorShareTheSameRead()
    {
        var input = new Observed();
        var result = RuleProfileMaps.MapToRequiredValue(input);
        Assert.Equal(1, result.Value);
        Assert.Equal(1, input.Reads);
    }

    [Fact]
    public void AssignableReferencesStillUseTheRegisteredMapAndNullCanClearANestedValue()
    {
        var cat = new Cat { Name = "Blue" };
        var view = RuleProfileMaps.MapToOwnerView(new(cat));
        Assert.NotSame(cat, view.Pet);
        Assert.Equal("Blue", view.Pet.Name);
        var target = new PetView { Pet = new CatDto() };
        var patch = RuleProfileMaps.PatchPetView(new(PatchValue<Cat>.Null), target);
        Assert.Null(target.Pet);
        Assert.True(patch.Contains(PetViewMembers.Pet));
    }

    [Fact]
    public void ChildErrorsReachTheParentWithoutPartialWrites()
    {
        var target = new Composite { Marker = 10, Part = new(20), Version = 3 };
        var invalid = new CompositeEdit(99, new("bad"), "4");
        var result = RuleProfileMaps.TryPatchComposite(invalid, target);
        Assert.Equal("Part.Code", result.GetError(0).MemberPath);
        Assert.Equal((10, 20, 3), (target.Marker, target.Part.Code, target.Version));
        var failed = RuleProfileMaps.TryMapToComposite(invalid with { Version = "-" });
        Assert.Equal(2, failed.ErrorCount);
        Assert.Equal("Part.Code", failed.GetError(0).MemberPath);
        Assert.Equal("Version", failed.GetError(1).MemberPath);
        var valid = RuleProfileMaps.TryMapToComposite(invalid with { Part = new("8") }).Value;
        Assert.Equal((99, 8, 4), (valid.Marker, valid.Part!.Code, valid.Version));
        Assert.Null(RuleProfileMaps.TryMapToComposite(invalid with { Part = null }).Value.Part);
    }

    [Fact]
    public void InvalidFieldsNeverLeavePartialUpdates()
    {
        var target = new Mutable { Amount = 20, Text = "before" };
        var request = new Edit("invalid", "after");
        var result = RuleProfileMaps.TryPatchMutable(request, target);
        Assert.False(result.IsSuccess);
        Assert.Throws<MappingException>(() => RuleProfileMaps.MapIntoMutable(request, target));
        Assert.Equal((20, "before"), (target.Amount, target.Text));
        var change = RuleProfileMaps.TryPatchMutable(new("12", default), target);
        Assert.True(change.Value.Contains(MutableMembers.Amount));
        Assert.Equal((12, "before"), (target.Amount, target.Text));
    }
}
