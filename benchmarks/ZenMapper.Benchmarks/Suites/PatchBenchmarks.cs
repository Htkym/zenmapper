using BenchmarkDotNet.Attributes;
using ZenMapper.ZenValidation;
using ZenValidation;

namespace ZenMapper.Benchmarks;

[BenchmarkCategory("M08", "Patch")]
public class PatchUnchangedBenchmarks() : PatchBenchmarks(false, false);

[BenchmarkCategory("M09", "Patch")]
public class PatchChangedBenchmarks() : PatchBenchmarks(true, false);

[BenchmarkCategory("M08", "Validation")]
public class ValidatedUnchangedBenchmarks() : PatchBenchmarks(false, true);

[BenchmarkCategory("M09", "Validation")]
public class ValidatedChangedBenchmarks() : PatchBenchmarks(true, true);

public abstract class PatchBenchmarks(bool change, bool validate) : Suite<PatchMask<MutableOrder>>
{
    private readonly MutableOrder _order = new();
    private readonly PatchOrderRequest _first = new() { Id = 50, Price = 100, Quantity = 3, Coupon = PatchValue<string>.Null };
    private readonly PatchOrderRequest _second = new() { Id = 50, Price = 120, Quantity = 4, Coupon = PatchValue<string>.Null };
    private readonly PatchValidationBridge<MutableOrder> _bridge = new(OrderRules.Instance, MutableOrderMembers.TryGetMemberName);
    private int _index;
    private PatchOrderRequest Next => change && (_index++ & 1) == 0 ? _second : _first;
    internal override int Samples => 2;

    [Benchmark(Baseline = true)]
    public override PatchMask<MutableOrder> Manual()
    {
        var p = Next;
        var d = _order;
        ulong bits = 0;
        if (p.Id.IsSpecified && p.Id.Value != d.Id) { d.Id = p.Id.Value; bits |= 1; }
        if (p.Price.IsSpecified && p.Price.Value != d.Price) { d.Price = p.Price.Value; bits |= 2; }
        if (p.Quantity.IsSpecified && p.Quantity.Value != d.Quantity) { d.Quantity = p.Quantity.Value; bits |= 4; }
        if (p.Discount.IsSpecified && p.Discount.Value != d.Discount) { d.Discount = p.Discount.Value; bits |= 8; }
        if (p.Customer.IsSpecified && p.Customer.Value != d.Customer) { d.Customer = p.Customer.Value; bits |= 16; }
        if (p.Warehouse.IsSpecified && p.Warehouse.Value != d.Warehouse) { d.Warehouse = p.Warehouse.Value; bits |= 32; }
        if (p.Currency.IsSpecified && p.Currency.Value != d.Currency) { d.Currency = p.Currency.Value; bits |= 64; }
        if (p.Tax.IsSpecified && p.Tax.Value != d.Tax) { d.Tax = p.Tax.Value; bits |= 128; }
        if (p.Shipping.IsSpecified && p.Shipping.Value != d.Shipping) { d.Shipping = p.Shipping.Value; bits |= 256; }
        if (p.Priority.IsSpecified && p.Priority.Value != d.Priority) { d.Priority = p.Priority.Value; bits |= 512; }
        if (p.Salesperson.IsSpecified && p.Salesperson.Value != d.Salesperson) { d.Salesperson = p.Salesperson.Value; bits |= 1024; }
        if (p.Coupon.IsSpecified && p.Coupon.Value != d.Coupon) { d.Coupon = p.Coupon.Value; bits |= 2048; }
        return Validate(new(bits));
    }

    [Benchmark]
    public PatchMask<MutableOrder> ZenMapper() => Validate(ZenProfileMaps.PatchMutableOrder(Next, _order).Mask);

    private PatchMask<MutableOrder> Validate(PatchMask<MutableOrder> mask)
    {
        if (validate && !mask.IsEmpty && !_bridge.Validate(_order, mask).IsValid)
            throw new InvalidOperationException("Patch failed validation");
        return mask;
    }

    internal override void Compare(PatchMask<MutableOrder> expected, PatchMask<MutableOrder> actual, int step, string path)
    {
        Require(actual == expected && actual == new PatchMask<MutableOrder>(change ? 6UL : 0), path);
        Require(_order.Writes == (change ? 2 * (step + 1) : 0), $"{path} setter count");
        var baseline = new MutableOrder();
        if (change && step % 2 == 0)
        {
            baseline.Price = 120;
            baseline.Quantity = 4;
        }
        Verify.Same(baseline, _order, path);
        if (!validate || step != 0) return;
        var delta = _bridge.ToPropertyMask(actual);
        var affected = OrderRules.GetAffectedMask(delta);
        Require(affected == new PropertyMask(change ? 14UL : 0), $"{path} affected rules: {affected}");
        var invalid = new MutableOrder { Price = 1, Customer = -1 };
        var validation = _bridge.Validate(invalid, actual);
        Require(change ? validation.Count == 1 && validation[0].PropertyId == 3 : validation.IsValid,
            $"{path} must only revalidate affected fields");
    }
}
