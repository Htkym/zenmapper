using ZenMapper.ZenValidation;

namespace ZenMapper.Integration.Tests;

public sealed class TransactionalTests
{
    private static readonly IMapper Mapper = AppZenMapper.Default;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedChangesRestoreAllValuesAndReturnAnEmptyMask(bool snapshot)
    {
        var target = new Invoice { Id = 7, Total = 100, Discount = 12 };
        var original = target with { };
        var patch = new InvoicePatch(10, 19);
        var result = snapshot
            ? Mapper.PatchAndValidate(patch, target, InvoiceRules.Instance, static x => x with { },
                static (before, after) => (after.Total, after.Discount) = (before.Total, before.Discount))
            : Mapper.PatchAndValidate(patch, target, InvoiceRules.Instance);
        Assert.False(result.IsValid);
        Assert.Equal("over-budget", result.Validation[0].ErrorCode);
        Assert.False(result.HasChanges);
        Assert.Equal(original, target);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidatorFaultRestoresTheInvoiceAndPropagatesTheFailure(bool snapshot)
    {
        var invoice = new Invoice { Id = 7, Total = 100, Discount = 12 };
        var patch = new InvoicePatch(25);
        var validator = new ExternalRules(static _ => throw new IOException("Rule unavailable"));
        Assert.Throws<IOException>(() => snapshot
            ? Mapper.PatchAndValidate(patch, invoice, validator, static x => x with { },
                static (before, after) => after.Total = before.Total)
            : Mapper.PatchAndValidate(patch, invoice, validator));
        Assert.Equal(100, invoice.Total);
    }

    [Fact]
    public void ATotalChangeRechecksDiscountAndSkipsAnUnrelatedFailure()
    {
        var invoice = new Invoice { Id = -1, Total = 50, Discount = 10 };
        var prepared = new PatchValidationBridge<Invoice>(InvoiceRules.Instance, InvoiceMembers.TryGetMemberName);
        var accepted = Mapper.PatchAndValidate(new InvoicePatch(40), invoice, prepared);
        Assert.True(accepted.IsValid);
        Assert.True(accepted.Patch.Contains(InvoiceMembers.Total));
        Assert.Equal(40, invoice.Total);
        var rejected = Mapper.PatchAndValidate(new InvoicePatch(2), invoice, prepared);
        Assert.False(rejected.IsValid);
        Assert.Single(rejected.Validation.ToDictionary());
        Assert.Equal("Discount", rejected.Validation[0].PropertyPath);
        Assert.Equal(40, invoice.Total);
        var unchanged = Mapper.PatchAndValidate(new InvoicePatch(40), invoice, prepared);
        Assert.True(unchanged.IsValid);
        Assert.False(unchanged.HasChanges);
    }

    [Fact]
    public void LookupsAreIsolatedByValidatorAndBinding()
    {
        var invoice = new Invoice { Id = -1, Total = 50, Discount = 10 };
        var patch = new InvoicePatch(30);
        var fallback = Mapper.PatchAndValidate(patch, invoice, InvoiceRules.Instance, memberLookup: Missing);
        Assert.False(fallback.IsValid);
        Assert.Equal(50, invoice.Total);
        Assert.True(Mapper.PatchAndValidate(patch, invoice, InvoiceRules.Instance).IsValid);
        Assert.Equal(30, invoice.Total);

        static bool Missing(ushort id, out string? name)
        {
            name = null;
            return false;
        }
    }

    [Fact]
    public void TransactionalPatchSkipsEmptyMasksAndAllocatesNothingAfterBinding()
    {
        var invoice = new Invoice { Id = 1, Total = 50, Discount = 10 };
        var validator = InvoiceRules.Instance;
        var first = new InvoicePatch(40);
        var second = new InvoicePatch(50);
        var invalid = new InvoicePatch(5, 6);
        for (int i = 0; i < 2000; i++)
        {
            Mapper.PatchAndValidate((i & 1) == 0 ? first : second, invoice, validator);
            Mapper.PatchAndValidate(invalid, invoice, validator);
        }
        int changed = 0;
        int restored = 0;
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
        {
            var patch = (i & 2) == 0 ? first : second;
            var result = Mapper.PatchAndValidate(patch, invoice, validator);
            changed += result.Patch.ChangedCount;
            var rejected = Mapper.PatchAndValidate(invalid, invoice, validator);
            if (!rejected.IsValid && !rejected.HasChanges && invoice.Total == patch.Total.Value && invoice.Discount == 10)
                restored++;
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(5000, changed);
        Assert.Equal(10000, restored);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void IncompleteSnapshotsFailBeforeMutation()
    {
        var invoice = new Invoice { Id = 1, Total = 50, Discount = 10 };
        var patch = new InvoicePatch(20);
        Assert.Throws<ArgumentException>(() =>
            Mapper.PatchAndValidate(patch, invoice, InvoiceRules.Instance, snapshotFactory: static x => x with { }));
        Assert.Throws<InvalidOperationException>(() =>
            Mapper.PatchAndValidate(patch, invoice, InvoiceRules.Instance, static x => x, static (_, _) => { }));
        Assert.Equal(50, invoice.Total);
    }
}
