using CsCheck;

namespace ZenMapper.Tests;

public class Entity
{
    public int? Quantity { get => field; set { field = value; Writes++; } }
    public int Writes { get; private set; }
}

public sealed class Cart : Entity
{
    public string? Coupon { get => field; set { field = value; CouponWrites++; } }
    public int CouponWrites { get; private set; }
}

public sealed record PatchRequest(PatchValue<int> Quantity, PatchValue<string> Coupon);
public class PatchFields
{
    public virtual PatchValue<int> Quantity { get; init; }
    public PatchValue<string> Coupon { get; init; }
}

public sealed class ComputedPatch : PatchFields
{
    public int Reads { get; private set; }
    public override PatchValue<int> Quantity => ++Reads == 1 ? 5 : 6;
}

public sealed class HiddenPatch : PatchFields
{
    public int Reads { get; private set; }
    internal new PatchValue<string> Coupon => ++Reads == 1 ? "first" : "second";
}

public sealed record Raw(string Id, string Date, string Day, long Small);
public sealed record OptionalNumbers(long? Small, double? Quantity);
public readonly record struct NarrowNumbers(short? Small, int Quantity);
public sealed record Parsed(int Id, DateOnly Date, DayOfWeek Day, byte Small)
{
    public static int Created { get; private set; }
    public byte Small { get; init; } = Count(Small);
    private static byte Count(byte value) { Created++; return value; }
}

public sealed class EditProfile : Profile
{
    public EditProfile()
    {
        CreateMap<PatchRequest, Cart>().EnablePatch();
        CreateMap<PatchFields, Cart>().EnablePatch();
        CreateMap<HiddenPatch, Cart>().EnablePatch();
        CreateMap<OptionalNumbers, NarrowNumbers>()
            .ForMember(d => d.Quantity, o => o.NullSubstitute(-1))
            .EnableTryMap();
        CreateMap<Raw, Parsed>().ForMember(d => d.Id, o => o.TryParseFrom(x => x.Id, "row.id")).EnableTryMap();
    }
}

public sealed class PatchPropertyTests
{
    private static PatchValue<T> Field<T>(int state, T value) => state switch
    {
        0 => default,
        1 => PatchValue<T>.Null,
        _ => PatchValue<T>.From(value)
    };

    [Fact]
    public void PatchMatchesOracleAndInvokesSettersOnce()
    {
        Gen.Select(Gen.Int, Gen.String, Gen.Int[0, 2], Gen.Int[0, 2], Gen.Int, Gen.String)
            .Sample((original, code, a, b, quantity, coupon) =>
            {
                var cart = new Cart { Quantity = original, Coupon = code };
                var patch = new PatchRequest(Field(a, quantity), Field(b, coupon));
                int? expectedQuantity = a == 0 ? original : a == 1 ? null : quantity;
                var expectedCoupon = b == 0 ? code : b == 1 ? null : coupon;
                var changed = EditProfileMaps.PatchCart(patch, cart);
                var again = AppZenMapper.Default.Patch(patch, cart);
                return cart.Quantity == expectedQuantity && cart.Coupon == expectedCoupon &&
                    changed.Contains(CartMembers.Quantity) == (original != expectedQuantity) &&
                    changed.Contains(CartMembers.Coupon) == (code != expectedCoupon) &&
                    cart.Writes == (original == expectedQuantity ? 1 : 2) &&
                    cart.CouponWrites == (code == expectedCoupon ? 1 : 2) && !again.HasChanges;
            });
        Assert.True(CartMembers.TryGetMemberToken("Coupon", out var token));
        Assert.Equal(2, token.Id);
        Assert.True(CartMembers.TryGetMemberName(token.Id, out var name));
        Assert.Equal("Coupon", name);
    }

    private struct Guard(bool fail) : IPatchGuard<Cart>
    {
        public bool Called;
        public bool Accept(Cart destination, PatchMask<Cart> mask)
        {
            Called = true;
            Assert.Equal(20, destination.Quantity);
            Assert.Equal(2, mask.ChangedCount);
            if (fail) throw new ArithmeticException();
            return false;
        }
    }

    [Fact]
    public void GuardRestoresValuesOnInvalidAndException()
    {
        var cart = new Cart { Quantity = 10, Coupon = "A" };
        var patch = new PatchRequest(20, PatchValue<string>.Null);
        var guard = new Guard(false);
        var guarded = (IGuardedPatcher<PatchRequest, Cart>)AppZenMapper.Default;
        Assert.False(guarded.Patch(patch, cart, ref guard).HasChanges);
        Assert.True(guard.Called);
        Assert.Equal((10, "A"), (cart.Quantity, cart.Coupon));
        guard = new(true);
        Assert.Throws<ArithmeticException>(() => guarded.Patch(patch, cart, ref guard));
        Assert.Equal((10, "A"), (cart.Quantity, cart.Coupon));
        guard = new(true);
        Assert.False(guarded.Patch(new(10, "A"), cart, ref guard).HasChanges);
        Assert.False(guard.Called);
    }

    [Fact]
    public void PatchReadsOverriddenPropertiesOnce()
    {
        var patch = new ComputedPatch { Coupon = "first" };
        var cart = new Cart();
        var result = EditProfileMaps.PatchCart(patch, cart);
        Assert.Equal(1, patch.Reads);
        Assert.Equal((5, "first"), (cart.Quantity, cart.Coupon));
        Assert.Equal(2, result.Mask.ChangedCount);
    }

    [Fact]
    public void PatchSnapshotsAGetterThatHidesAnInheritedAutoProperty()
    {
        var patch = new HiddenPatch();
        var cart = new Cart();
        EditProfileMaps.PatchCart(patch, cart);
        Assert.Equal(1, patch.Reads);
        Assert.Equal("first", cart.Coupon);
    }

    [Fact]
    public void ReferenceRoutesBindToDelegatesAndKeepExplicitInCalls()
    {
        Func<PatchRequest, Cart, PatchResult<Cart>> apply = EditProfileMaps.PatchCart;
        Func<OptionalNumbers, MapResult<NarrowNumbers>> parse = EditProfileMaps.TryMapToNarrowNumbers;
        var cart = new Cart { Coupon = "é" };
        var request = new PatchRequest(default, new string('é', 1));
        Assert.False(apply(request, cart).HasChanges);
        Assert.Equal(1, cart.CouponWrites);
        request = request with { Coupon = "é" };
        Assert.True(EditProfileMaps.PatchCart(in request, cart).Contains(CartMembers.Coupon));
        Assert.Equal(2, cart.CouponWrites);
        var numbers = new OptionalNumbers(23, 7.5);
        Assert.Equal(new NarrowNumbers(23, 7), parse(numbers).Value);
        Assert.Equal(parse(numbers).Value, EditProfileMaps.TryMapToNarrowNumbers(in numbers).Value);
    }

    [Fact]
    public void OptionalNumericConversionsPreserveNullAndCheckPresentValues()
    {
        Assert.Equal(new NarrowNumbers(null, -1), EditProfileMaps.TryMapToNarrowNumbers(new(null, null)).Value);
        Assert.Equal(new NarrowNumbers(23, 7), EditProfileMaps.TryMapToNarrowNumbers(new(23, 7.5)).Value);
        var failure = EditProfileMaps.TryMapToNarrowNumbers(new(long.MaxValue, double.NaN));
        Assert.Equal(2, failure.ErrorCount);
        Assert.Equal("Small", failure.GetError(0).MemberName);
        Assert.Equal("Quantity", failure.GetError(1).MemberName);
    }

    [Fact]
    public void PreflightCollectsErrorsWithoutConstructingInvalidResults()
    {
        IMapper mapper = AppZenMapper.Default;
        var invalid = new Raw("x", "bad", "?", 256);
        var count = Parsed.Created;
        var failure = mapper.TryMap<Raw, Parsed>(invalid);
        Assert.False(failure.TryGetValue(out _));
        Assert.Equal(count, Parsed.Created);
        Assert.Equal(4, failure.ErrorCount);
        Assert.Equal("row.id", failure.GetError(0).ErrorCode);
        Assert.Equal(["Id", "Date", "Day", "Small"], Enumerable.Range(0, 4).Select(i => failure.GetError(i).MemberName));
        var valid = new Raw("42", "2026-10-11", "Monday", 255);
        var row = EditProfileMaps.TryMapToParsed(valid).Value;
        Assert.Equal(new Parsed(42, new(2026, 10, 11), DayOfWeek.Monday, 255), row);
        var bad = valid with { Id = "bad" };
        var start = GC.GetAllocatedBytesForCurrentThread();
        var errors = 0;
        for (int i = 0; i < 1000; i++) errors += EditProfileMaps.TryMapToParsed(bad).ErrorCount;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(1000, errors);
        Assert.Equal(0, allocated);
    }
}
