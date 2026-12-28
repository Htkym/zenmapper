using ZenValidation;
using ZenMapper.ZenValidation;

namespace ZenMapper.Integration.Tests;

public sealed class ValidationTests
{
    private static readonly IMapper Mapper = AppZenMapper.Default;

    [Fact]
    public void ValidationOnEitherSideRejectsAnInvalidInvoice()
    {
        var source = new Invoice { Id = 3, Total = 17, Discount = 18 };
        var rejected = Mapper.ValidateAndMap<Invoice, InvoiceDto>(source, InvoiceRules.Instance);
        Assert.Null(rejected.Value);
        Assert.Equal("over-budget", rejected.Validation[0].ErrorCode);
        var dto = new InvoiceDto(3, 17, 18);
        var mapped = Mapper.MapAndValidate<InvoiceDto, Invoice>(dto, InvoiceRules.Instance);
        Assert.Null(mapped.Value);
        Assert.Equal("over-budget", mapped.Validation[0].ErrorCode);
        source.Discount = 12;
        Assert.Equal(dto with { Discount = 12 }, Mapper.ValidateAndMap<Invoice, InvoiceDto>(source, InvoiceRules.Instance).Value);
    }

    [Fact]
    public void ReorderedUnknownAndOverflowedBitsUseSafeValidation()
    {
        var bridge = new PatchValidationBridge<Invoice>(InvoiceRules.Instance, Lookup);
        var total = PatchMask<Invoice>.FromBit(65);
        var id = PatchMask<Invoice>.FromBit(2);
        Assert.Equal(InvoiceRules.Members.Total.Mask | InvoiceRules.Members.Id.Mask, bridge.ToPropertyMask(total | id));
        Assert.Equal(InvoiceRules.Members.Total.Mask, PatchValidationBridge.ToPropertyMask(total, InvoiceRules.Instance, Lookup));
        Assert.Equal(PropertyMask.All, bridge.ToPropertyMask(total | PatchMask<Invoice>.FromBit(81)));
        Assert.Equal(PropertyMask.All, bridge.ToPropertyMask(PatchMask<Invoice>.FromBit(128)));
        var source = new Invoice { Id = 0, Total = 12, Discount = 15 };
        Assert.Equal(1, bridge.Validate(source, total).Count);
        Assert.Equal(2, bridge.Validate(source, PatchMask<Invoice>.FromBit(46)).Count);
        Assert.True(bridge.Validate(source, default).IsValid);

        static bool Lookup(ushort id, out string? name)
        {
            name = id switch
            {
                65 => nameof(Invoice.Total),
                2 => nameof(Invoice.Id),
                46 => "Unknown",
                _ => null
            };
            return name is not null;
        }
    }
}
