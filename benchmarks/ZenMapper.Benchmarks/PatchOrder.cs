using ZenValidation;

namespace ZenMapper.Benchmarks;

public sealed class PatchOrderRequest
{
    public PatchValue<int> Id { get; init; }
    public PatchValue<int> Price { get; init; }
    public PatchValue<int> Quantity { get; init; }
    public PatchValue<int> Discount { get; init; }
    public PatchValue<int> Customer { get; init; }
    public PatchValue<int> Warehouse { get; init; }
    public PatchValue<int> Currency { get; init; }
    public PatchValue<int> Tax { get; init; }
    public PatchValue<int> Shipping { get; init; }
    public PatchValue<int> Priority { get; init; }
    public PatchValue<int> Salesperson { get; init; }
    public PatchValue<string> Coupon { get; init; }
}

public sealed class MutableOrder
{
    public int Id { get; set { Writes++; field = value; } } = 50;
    public int Price { get; set { Writes++; field = value; } } = 100;
    public int Quantity { get; set { Writes++; field = value; } } = 3;
    public int Discount { get; set { Writes++; field = value; } } = 20;
    public int Customer { get; set { Writes++; field = value; } } = 14;
    public int Warehouse { get; set { Writes++; field = value; } } = 9;
    public int Currency { get; set { Writes++; field = value; } } = 392;
    public int Tax { get; set { Writes++; field = value; } } = 8;
    public int Shipping { get; set { Writes++; field = value; } } = 1;
    public int Priority { get; set { Writes++; field = value; } } = 2;
    public int Salesperson { get; set { Writes++; field = value; } } = 17;
    public string? Coupon { get; set { Writes++; field = value; } }
    internal int Writes;
}

[ZenValidator]
public sealed partial class OrderRules : Validator<MutableOrder>
{
    protected override void DefineRules(RuleBuilder<MutableOrder> rules)
    {
        rules.For(x => x.Id).GreaterThan(0);
        rules.For(x => x.Price).GreaterThan(0);
        rules.For(x => x.Quantity).GreaterThan(0);
        rules.For(x => x.Discount).Must((in MutableOrder x, int amount) => amount <= x.Price * x.Quantity);
        rules.For(x => x.Customer).GreaterThan(0);
        rules.For(x => x.Warehouse).GreaterThan(0);
        rules.For(x => x.Currency).GreaterThan(0);
        rules.For(x => x.Tax).GreaterThanOrEqualTo(0);
        rules.For(x => x.Shipping).GreaterThan(0);
        rules.For(x => x.Priority).GreaterThan(0);
        rules.For(x => x.Salesperson).GreaterThan(0);
        rules.For(x => x.Coupon).Must(code => code == null || code.Length <= 20);
    }
}
