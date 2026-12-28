using System.Globalization;
using CsCheck;
using ZenMapper.Internal;

namespace ZenMapper.Tests;

public sealed class NumericTests
{
    [Fact]
    public void FastPathsPreserveInvariantSyntaxRangeAndDecimalScale()
    {
        const string alphabet = "0123456789.,+-eE$ \t\0１２٣";
        var arbitrary = Gen.String[Gen.Int[0, alphabet.Length - 1].Select(i => alphabet[i]), 0, 35];
        Gen.Select(arbitrary, Gen.Int, Gen.Long, Gen.Decimal).Sample((text, integer, wide, amount) =>
            Equal(text) && Equal(integer.ToString(CultureInfo.InvariantCulture)) &&
            Equal(wide.ToString(CultureInfo.InvariantCulture)) && Equal(amount.ToString(CultureInfo.InvariantCulture)));
        foreach (var value in new string?[] { null, ".", ".3", "3.", "3.00000", ",2", "+0.0", "-0.00", "18446744073709551616", "999999999", "1,000.00", "1,23-", "12\0" })
            Assert.True(Equal(value), value);
    }

    [Fact]
    public void FloatingPointNarrowingMatchesCheckedConversionAtBothLimits()
    {
        static bool Matches(double number)
        {
            var success = MapConversion.TryNumber<double, int>(number, out var actual);
            try
            {
                var expected = checked((int)number);
                return success && actual == expected;
            }
            catch (OverflowException)
            {
                return !success;
            }
        }

        Gen.Long.Select(BitConverter.Int64BitsToDouble).Sample(Matches);
        Assert.True(Matches(double.BitDecrement((double)int.MaxValue + 1)));
        Assert.True(Matches(double.BitIncrement((double)int.MinValue - 1)));
        Assert.False(MapConversion.TryNumber<double, long>(Math.ScaleB(1, 63), out _));
        Assert.True(MapConversion.TryNumber<double, long>(double.BitDecrement(Math.ScaleB(1, 63)), out _));
        Assert.True(MapConversion.TryNumber<double, uint>(double.BitIncrement(-1), out var zero));
        Assert.Equal(0u, zero);
    }

    private static bool Equal(string? text)
    {
        var culture = CultureInfo.InvariantCulture;
        if (int.TryParse(text, NumberStyles.Integer, culture, out var i) != MapConversion.TryInt32(text, out var actualI) || i != actualI) return false;
        if (long.TryParse(text, NumberStyles.Integer, culture, out var l) != MapConversion.TryInt64(text, out var actualL) || l != actualL) return false;
        if (decimal.TryParse(text, NumberStyles.Number, culture, out var d) != MapConversion.TryDecimal(text, out var actualD)) return false;
        return decimal.GetBits(d).SequenceEqual(decimal.GetBits(actualD));
    }
}
