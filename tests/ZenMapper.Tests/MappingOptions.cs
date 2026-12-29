namespace ZenMapper.Tests;

public enum State : byte { Queued = 1, Ready = 2, Ok = Ready }
public enum LocalState : byte { Ready = 2, Ok = Ready, Queued = 1 }
public enum RemoteState { Queued = 2, Ready = 1, Ok = Ready }

public record Entry(State? Current);
public record LocalEntry(LocalState? Status);
public record RemoteEntry(RemoteState? Status);
public record RequiredEntry(RemoteState Current);
public record EditState(PatchValue<State> Current);
public sealed class MutableState
{
    public RemoteState? Current { get; set; }
}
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
        CreateMap<Batch, BatchView>().ForCtorParam("Pending", o => o.MapFrom(s => s.Pending)).ReverseMap();
        CreateMap<Item, ItemView>().ReverseMap().ConstructUsing(s => new Item(s.Key + "!"));
        CreateMap<State, RemoteState>();
    }
}

public sealed class MappingOptions
{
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
        var item = OptionsProfileMaps.MapToItem(new("A", 3));
        Assert.Equal("A!", item.Key);
        Assert.Equal(3, item.Count);
    }
}
