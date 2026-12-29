namespace ZenMapper.Tests;

public enum State : byte { Queued = 1, Ready = 2, Ok = Ready }
public enum LocalState : byte { Ready = 2, Ok = Ready, Queued = 1 }
public enum RemoteState { Queued = 2, Ready = 1, Ok = Ready }
public enum CustomState : byte { Queued = 1, Ready = 2, Ok = Ready }

public record Entry(State? Current);
public record LocalEntry(LocalState? Status);
public record RemoteEntry(RemoteState? Status);
public record RequiredEntry(RemoteState Current);
public record EditState(PatchValue<State> Current, PatchValue<int> Id = default);
public sealed record UpdateState(int Id, State? Input, bool Apply)
{
    public int Reads { get; private set; }
    public State? Current { get { Reads++; return Input; } }
}
public record Overrides(LocalState? Current, List<Item> Items, List<Item> More, List<int> Ids);
public record Overridden(CustomState? Current, IReadOnlyList<Item> Items, ICollection<Item> More, IEnumerable<int> Ids);
public record ProjectedState(CustomState? Status);
public sealed class MutableState
{
    public int Id { get; set; }
    public RemoteState? Current { get; set; }
}
public class HookState
{
    public int Id { get; set; }
    public State Current { get; set; }
}
public record Envelope(Entry Part);
public record RemoteEnvelope(RemoteEntry Part);
public record Batch(List<Entry> Pending, IEnumerable<Entry>? Entries, Entry[] Results);
public record BatchView(IReadOnlyCollection<LocalEntry> Pending, ICollection<LocalEntry>? Entries, IEnumerable<LocalEntry> Results);

public sealed class Item(string key)
{
    public string Key { get; } = key;
    public int Count { get; set; }
}

public record ItemView(string Key, int Count);

public sealed class OptionsProfile : Profile
{
    public OptionsProfile()
    {
        CreateMap<Entry, LocalEntry>().ForMember(d => d.Status, o => o.MapFrom(s => s.Current))
            .EnableProjection().ReverseMap().EnableProjection();
        CreateMap<Entry, RemoteEntry>().ForCtorParam("Status", o => o.MapFrom(s => s.Current))
            .EnableTryMap().ReverseMap();
        CreateMap<Entry, RequiredEntry>().ForMember(d => d.Current, o => o.NullSubstitute(RemoteState.Queued));
        CreateMap<EditState, MutableState>().EnablePatch();
        CreateMap<HookState, MutableState>().BeforeMap((s, d) => s.Current = State.Ready);
        CreateMap<Envelope, RemoteEnvelope>().EnableTryMap();
        CreateMap<UpdateState, MutableState>().ForMember(d => d.Current, o => o.PreCondition(s => s.Apply));
        CreateMap<Overrides, Overridden>();
        CreateMap<LocalEntry, ProjectedState>().EnableProjection();
        CreateMap<LocalState, CustomState>()
            .ConvertUsing(s => s == LocalState.Ready ? CustomState.Queued : CustomState.Ready)
            .EnableProjection();
        CreateMap<Item, Item>().ConvertUsing(s => new Item(s.Key + "*"));
        CreateMap<Batch, BatchView>().ForCtorParam("Pending", o => o.MapFrom(s => s.Pending)).ReverseMap();
        CreateMap<Item, ItemView>().ReverseMap().ConstructUsing(s => new Item(s.Key + "!"));
        CreateMap<State, RemoteState>();
    }
}

public sealed class MappingOptions
{
    [Fact]
    public void RegisteredEnumConverterOverridesTheMatchingNumericLayout()
    {
        var output = OptionsProfileMaps.MapToOverridden(new(LocalState.Ready, [], [], []));
        Assert.Equal(CustomState.Queued, output.Current);
        Assert.Null(OptionsProfileMaps.MapToOverridden(new(null, [], [], [])).Current);
        var project = OptionsProfileMaps.LocalEntryToProjectedStateProjection.Compile();
        Assert.Equal(CustomState.Ready, project(new(LocalState.Queued)).Status);
        Assert.Null(project(new(null)).Status);
    }

    [Fact]
    public void CollectionInterfacesHonorRegisteredElementMapsAndShareUnmappedValues()
    {
        var input = new Overrides(null, [new Item("A")], [new Item("B")], [3]);
        var output = OptionsProfileMaps.MapToOverridden(input);
        Assert.Equal("A*", Assert.Single(output.Items).Key);
        Assert.Equal("B*", Assert.Single(output.More).Key);
        Assert.Same(input.Ids, output.Ids);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidEnumDoesNotLeaveAnEarlierWrite(bool patch)
    {
        var item = new MutableState { Id = 1, Current = RemoteState.Ready };
        var edit = new EditState((State)42, 2);
        if (patch) Assert.Throws<ArgumentOutOfRangeException>(() => OptionsProfileMaps.PatchMutableState(edit, item));
        else Assert.Throws<ArgumentOutOfRangeException>(() => AppZenMapper.Default.MapInto(edit, item));
        Assert.Equal(1, item.Id);
        Assert.Equal(RemoteState.Ready, item.Current);
    }

    [Fact]
    public void UpdatePreflightsOnlyEnabledEnumsAndAcceptsNull()
    {
        var item = new MutableState { Id = 1, Current = RemoteState.Ready };
        var invalid = new UpdateState(2, (State)42, true);
        Assert.Throws<ArgumentOutOfRangeException>(() => OptionsProfileMaps.MapIntoMutableState(invalid, item));
        Assert.Equal(1, item.Id);
        Assert.Equal(1, invalid.Reads);
        var skipped = new UpdateState(2, (State)42, false);
        OptionsProfileMaps.MapIntoMutableState(skipped, item);
        Assert.Equal(0, skipped.Reads);
        Assert.Equal(2, item.Id);
        Assert.Equal(RemoteState.Ready, item.Current);
        var clear = new UpdateState(2, null, true);
        OptionsProfileMaps.MapIntoMutableState(clear, item);
        Assert.Equal(1, clear.Reads);
        Assert.Null(item.Current);
    }

    [Fact]
    public void BeforeMapRunsBeforeReadingMutableEnumValues()
    {
        var target = new MutableState();
        OptionsProfileMaps.MapIntoMutableState(new HookState { Current = State.Queued }, target);
        Assert.Equal(RemoteState.Ready, target.Current);
    }

    [Fact]
    public void NestedEnumErrorsKeepTheMemberPath()
    {
        var result = OptionsProfileMaps.TryMapToRemoteEnvelope(new(new((State)42)));
        Assert.Equal("Part.Status", result.GetError(0).MemberPath);
    }

    [Fact]
    public void ReversibleCastsProjectRenamedNullableEnums()
    {
        var project = OptionsProfileMaps.EntryToLocalEntryProjection.Compile();
        var reverse = OptionsProfileMaps.LocalEntryToEntryProjection.Compile();
        Assert.Equal(LocalState.Ready, project(new(State.Ready)).Status);
        Assert.Equal(State.Queued, reverse(new(LocalState.Queued)).Current);
        Assert.Null(reverse(project(new(null))).Current);
    }

    [Fact]
    public void SwitchUsesMemberNamesAndRejectsUndefinedValues()
    {
        Assert.Equal(RemoteState.Ok, OptionsProfileMaps.MapToRemoteState(State.Ready));
        Assert.Equal(RemoteState.Ready, OptionsProfileMaps.MapToRemoteEntry(new(State.Ok)).Status);
        Assert.Equal(State.Queued, OptionsProfileMaps.MapToEntry(new RemoteEntry(RemoteState.Queued)).Current);
        Assert.Null(OptionsProfileMaps.MapToRemoteEntry(new(null)).Status);
        Assert.Equal(RemoteState.Queued, OptionsProfileMaps.MapToRequiredEntry(new(null)).Current);
        Assert.Equal(RemoteState.Ready, OptionsProfileMaps.MapToRequiredEntry(new(State.Ready)).Current);
        Assert.Throws<ArgumentOutOfRangeException>(() => OptionsProfileMaps.MapToRemoteState((State)42));
        var result = OptionsProfileMaps.TryMapToRemoteEntry(new((State)42));
        Assert.False(result.IsSuccess);
        Assert.Equal("Status", result.GetError(0).MemberName);
    }

    [Fact]
    public void PatchingAnEnumDistinguishesOmissionNullAndValue()
    {
        var item = new MutableState { Current = RemoteState.Ready };
        OptionsProfileMaps.PatchMutableState(new(default), item);
        Assert.Equal(RemoteState.Ready, item.Current);
        OptionsProfileMaps.PatchMutableState(new(PatchValue<State>.Null), item);
        Assert.Null(item.Current);
        OptionsProfileMaps.PatchMutableState(new(State.Queued), item);
        Assert.Equal(RemoteState.Queued, item.Current);
    }

    [Fact]
    public void NestedCollectionsMapBothWaysAndPreserveNull()
    {
        var input = new Batch([new(State.Queued)], [new(null), new(State.Ready)], [new(State.Ready)]);
        var view = OptionsProfileMaps.MapToBatchView(input);
        Assert.Equal(LocalState.Queued, Assert.Single(view.Pending).Status);
        Assert.Equal([new LocalEntry(null), new LocalEntry(LocalState.Ready)], view.Entries!);
        Assert.Equal(LocalState.Ready, Assert.Single(view.Results).Status);
        var roundTrip = OptionsProfileMaps.MapToBatch(view);
        Assert.Equal(input.Pending, roundTrip.Pending);
        Assert.Equal(input.Entries, roundTrip.Entries);
        Assert.Equal(input.Results, roundTrip.Results);
        Assert.Null(OptionsProfileMaps.MapToBatchView(new([], null, [])).Entries);
    }

    [Fact]
    public void ReverseFactoryRunsBeforeMutableAssignments()
    {
        var item = OptionsProfileMaps.MapToItem(new ItemView("A", 3));
        Assert.Equal("A!", item.Key);
        Assert.Equal(3, item.Count);
    }
}
