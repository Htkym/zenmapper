using ZenValidation;

namespace ZenMapper.Integration.Tests;

public sealed record Invoice
{
    public int Id { get; set; }
    public int Total { get; set; }
    public int Discount { get; set; }
}

public sealed record InvoiceDto(int Id, int Total, int Discount);

public readonly record struct InvoicePatch(PatchValue<int> Total, PatchValue<int> Discount = default);
public sealed record RawAmount(string Text);
public readonly record struct ParsedAmount(int Value);

public sealed class BillingProfile : Profile
{
    public BillingProfile()
    {
        CreateMap<Invoice, InvoiceDto>();
        CreateMap<InvoiceDto, Invoice>();
        CreateMap<InvoicePatch, Invoice>()
            .ForMember(x => x.Id, option => option.Ignore())
            .EnablePatch();
        CreateMap<RawAmount, ParsedAmount>()
            .ForMember(x => x.Value, option => option.TryParseFrom(x => x.Text, "InvalidAmount"))
            .EnableTryMap();
    }
}

[ZenValidator]
public sealed partial class ExternalRules(Func<int, bool> check) : Validator<Invoice>
{
    protected override void DefineRules(RuleBuilder<Invoice> rules)
    {
        rules.For(x => x.Total).Must(check);
    }
}

[ZenValidator]
public sealed partial class InvoiceRules : Validator<Invoice>
{
    protected override void DefineRules(RuleBuilder<Invoice> rules)
    {
        rules.For(x => x.Id).GreaterThan(0);
        rules.For(x => x.Total).GreaterThan(0);
        rules.For(x => x.Discount).LessThanOrEqualTo(x => x.Total).WithErrorCode("over-budget");
    }
}
