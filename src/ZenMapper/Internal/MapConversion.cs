using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace ZenMapper.Internal;

/// <summary>Provides invariant conversion primitives for generated code.</summary>
public static class MapConversion
{
    /// <summary>Calls the destination parsing contract with invariant culture.</summary>
    public static bool TryParse<T>(string? text, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value)
        where T : IParsable<T> => T.TryParse(text, CultureInfo.InvariantCulture, out value);

    /// <summary>Parses an invariant signed 32-bit integer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryInt32(string? text, out int value)
    {
        if (TryDigits(text, out value)) return true;
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Parses an invariant signed 64-bit integer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool TryInt64(string? text, out long value)
    {
        if (TryDigits(text, out int number))
        {
            value = number;
            return true;
        }
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryDigits(string? text, out int number)
    {
        number = 0;
        if (text is not { Length: > 0 and <= 9 }) return false;
        foreach (var c in text)
        {
            var digit = c - '0';
            if ((uint)digit > 9) return false;
            number = number * 10 + digit;
        }
        return true;
    }

    /// <summary>Parses an invariant decimal while retaining its scale.</summary>
    public static bool TryDecimal(string? text, out decimal value)
    {
        if (text is { Length: > 0 and <= 9 })
        {
            var number = 0;
            int point = -1;
            for (int i = 0; i < text.Length; i++)
            {
                var digit = text[i] - '0';
                if ((uint)digit <= 9) number = number * 10 + digit;
                else if (text[i] == '.' && point < 0) point = i;
                else
                {
                    if (i == 0 && text[0] is not ('+' or '-') && !char.IsWhiteSpace(text[0]))
                    {
                        value = default;
                        return false;
                    }
                    return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
                }
            }
            if (point == 0 && text.Length == 1)
            {
                value = default;
                return false;
            }
            value = new decimal(number, 0, 0, false, (byte)(point < 0 ? 0 : text.Length - 1 - point));
            return true;
        }
        return decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out value);
    }

    /// <summary>Rejects nonfinite or out-of-range input before numeric conversion.</summary>
    public static bool TryNumber<TSource, TDestination>(TSource source, out TDestination value)
        where TSource : INumber<TSource>
        where TDestination : INumber<TDestination>, IMinMaxValue<TDestination>
    {
        value = default!;
        if (!TSource.IsFinite(source)) return false;
        if (typeof(TDestination) == typeof(float))
        {
            if (Math.Abs(double.CreateSaturating(source)) > float.MaxValue) return false;
        }
        else if (typeof(TDestination) == typeof(decimal))
        {
            if (Math.Abs(double.CreateSaturating(source)) >= Math.ScaleB(1, 96)) return false;
        }
        else if (typeof(TSource) == typeof(double) || typeof(TSource) == typeof(float))
        {
            var integer = Math.Truncate(double.CreateSaturating(source));
            if (integer < double.CreateSaturating(TDestination.MinValue) ||
                integer >= double.CreateSaturating(TDestination.MaxValue) + 1) return false;
        }
        else
        {
            var number = decimal.Truncate(decimal.CreateSaturating(source));
            if (number < decimal.CreateSaturating(TDestination.MinValue) || number > decimal.CreateSaturating(TDestination.MaxValue)) return false;
        }
        value = TDestination.CreateSaturating(source);
        return true;
    }

    /// <summary>Expands a nonempty mask of up to sixteen adjacent descriptor IDs.</summary>
    public static MapResult<T> Failures<T>(int start, int failed)
    {
        if ((uint)(failed - 1) >= ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(failed));
        var bits = (uint)failed;
        if (BitOperations.IsPow2(bits)) return Failure<T>(start + BitOperations.TrailingZeroCount(bits), null);
        return Multiple<T>(start, bits);
    }

    private static MapResult<T> Multiple<T>(int start, uint bits)
    {
        var errors = new MapErrorBuffer(stackalloc MapErrorToken[16]);
        while (bits != 0)
        {
            errors.Add(start + BitOperations.TrailingZeroCount(bits));
            bits &= bits - 1;
        }
        return errors.ToFailureResult<T>();
    }

    /// <summary>Returns a single error with an optional converter message.</summary>
    public static MapResult<T> Failure<T>(int descriptorId, string? message)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(descriptorId);
        return new(new MapErrorToken(descriptorId, DynamicSlot: message == null ? -1 : 0), MapErrorDescriptorRegistry.ResolveDelegate, message);
    }
}
