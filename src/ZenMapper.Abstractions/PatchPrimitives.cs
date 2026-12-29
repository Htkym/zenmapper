using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json.Serialization;

namespace ZenMapper;

/// <summary>Describes the presence of a field in a partial update.</summary>
public enum PatchState : byte
{
    /// <summary>The request omitted this field.</summary>
    Unspecified = 0,
    /// <summary>The request explicitly supplied null.</summary>
    Null = 1,
    /// <summary>The request supplied a non-null value.</summary>
    Value = 2
}

/// <summary>Preserves omission, explicit null and a supplied value across deserialization.</summary>
[JsonConverter(typeof(PatchValueJsonConverterFactory))]
public readonly struct PatchValue<T> : IEquatable<PatchValue<T>>
{
    private readonly T? _value;
    private readonly PatchState _state;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private PatchValue(T? value, PatchState state)
    {
        _value = value;
        _state = state;
    }

    /// <summary>Returns the default state, which leaves existing values unchanged.</summary>
    public static PatchValue<T> Unspecified => default;

    /// <summary>Requests an explicit clear.</summary>
    public static PatchValue<T> Null => new(default, PatchState.Null);

    /// <summary>Wraps a value, preserving an explicit null.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static PatchValue<T> From(T? value)
        => value is null ? Null : new(value, PatchState.Value);

    /// <summary>Gets the presence state.</summary>
    public PatchState State => _state;
    /// <summary>Returns true for both explicit null and a supplied value.</summary>
    public bool IsSpecified => _state != PatchState.Unspecified;
    /// <summary>Returns true only for an explicit clear.</summary>
    public bool IsNull => _state == PatchState.Null;
    /// <summary>Returns true only when a non-null value was supplied.</summary>
    public bool HasNonNullValue => _state == PatchState.Value;

    /// <summary>Reads a specified value. An omitted field throws InvalidOperationException.</summary>
    public T? Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state == PatchState.Unspecified
            ? throw new InvalidOperationException("Cannot read Value of an Unspecified PatchValue.")
            : _value;
    }

    /// <summary>Returns the stored value or the type default when the field was omitted.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T? GetValueOrDefault() => _value;

    /// <summary>Returns the fallback only for an omitted field.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T? GetValueOrDefault(T? defaultValue = default)
        => _state == PatchState.Unspecified ? defaultValue : _value;

    /// <summary>Converts a supplied value to a specified field.</summary>
    public static implicit operator PatchValue<T>(T? value) => From(value);

    /// <summary>Compares both presence and the supplied value.</summary>
    public bool Equals(PatchValue<T> other)
        => _state == other._state &&
           (_state != PatchState.Value || EqualityComparer<T?>.Default.Equals(_value, other._value));

    /// <inheritdoc/>
    public override bool Equals(object? obj) => obj is PatchValue<T> other && Equals(other);

    /// <inheritdoc/>
    public override int GetHashCode()
        => _state == PatchState.Value ? HashCode.Combine(_state, _value) : (int)_state;

    /// <summary>Tests for equal states and values.</summary>
    public static bool operator ==(PatchValue<T> left, PatchValue<T> right) => left.Equals(right);
    /// <summary>Tests for different states or values.</summary>
    public static bool operator !=(PatchValue<T> left, PatchValue<T> right) => !left.Equals(right);
}

/// <summary>Serializes a closed patch type using the configured JSON type metadata.</summary>
public sealed class PatchValueJsonConverter<T> : JsonConverter<PatchValue<T>>
{
    /// <inheritdoc/>
    public override bool HandleNull => true;

    /// <inheritdoc/>
    public override PatchValue<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return PatchValue<T>.Null;
        }

        var inner = JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
        return PatchValue<T>.From(inner);
    }

    /// <inheritdoc/>
    public override void Write(Utf8JsonWriter writer, PatchValue<T> value, JsonSerializerOptions options)
    {
        if (!value.IsSpecified || value.IsNull)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Value!, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
    }
}

/// <summary>Looks up statically registered converters without constructing types at runtime.</summary>
public sealed class PatchValueJsonConverterFactory : JsonConverterFactory
{
    private static readonly Dictionary<Type, JsonConverter> Converters = new();

    static PatchValueJsonConverterFactory()
    {
        Register<string>();
        Register<int>();
        Register<long>();
        Register<decimal>();
        Register<bool>();
        Register<Guid>();
        Register<DateTime>();
    }

    /// <summary>Registers a closed inner type before JSON metadata is resolved.</summary>
    public static void Register<T>()
    {
        lock (Converters)
        {
            if (!Converters.ContainsKey(typeof(PatchValue<T>)))
                Converters.Add(typeof(PatchValue<T>), new PatchValueJsonConverter<T>());
        }
    }

    /// <inheritdoc/>
    public override bool CanConvert(Type typeToConvert)
    {
        lock (Converters)
        {
            return Converters.ContainsKey(typeToConvert);
        }
    }

    /// <inheritdoc/>
    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        lock (Converters)
        {
            return Converters.TryGetValue(typeToConvert, out var converter)
                ? converter
                : throw new NotSupportedException($"Register the inner type for {typeToConvert} with PatchValueJsonConverterFactory.Register<T>().");
        }
    }
}

/// <summary>Identifies a property by its canonical position and declared name.</summary>
public readonly record struct MemberToken<TDestination>(ushort Id, string Name)
{
    /// <summary>Gets the single-member mask, or All if the position exceeds 127.</summary>
    public PatchMask<TDestination> Mask => PatchMask<TDestination>.FromBit(Id);
}

/// <summary>Stores 128 change bits in two words. A saturated mask requests full validation.</summary>
public readonly record struct PatchMask<TDestination>(ulong Low, ulong High = 0UL)
{
    /// <summary>Creates a saturated mask when a change cannot be represented.</summary>
    public PatchMask(ulong Low, ulong High, bool Overflowed) : this(
        Overflowed ? ulong.MaxValue : Low, Overflowed ? ulong.MaxValue : High)
    { }

    /// <summary>Signals full validation, including the case where all 128 bits are set.</summary>
    public bool Overflowed => (Low & High) == ulong.MaxValue;
    /// <summary>Represents no changes.</summary>
    public static PatchMask<TDestination> None => default;
    /// <summary>Conservatively includes every member.</summary>
    public static PatchMask<TDestination> All => new(ulong.MaxValue, ulong.MaxValue);

    /// <summary>Returns true if neither word has a set bit.</summary>
    public bool IsEmpty
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (Low | High) == 0UL;
    }

    /// <summary>Counts represented bits. A saturated mask reports 128.</summary>
    public int ChangedCount
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => BitOperations.PopCount(Low) + BitOperations.PopCount(High);
    }

    /// <summary>Creates one bit or saturates the mask at position 128 and above.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static PatchMask<TDestination> FromBit(ushort bit)
        => bit < 64
            ? new(1UL << bit, 0UL)
            : bit < 128
                ? new(0UL, 1UL << (bit - 64))
                : All;

    /// <summary>Tests a token belonging to the same destination type.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(MemberToken<TDestination> member)
        => member.Id < 64
            ? (Low & (1UL << member.Id)) != 0UL
            : member.Id < 128
                ? (High & (1UL << (member.Id - 64))) != 0UL
                : Overflowed;

    /// <summary>Tests whether two masks share a represented change.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Intersects(PatchMask<TDestination> other)
        => ((Low & other.Low) | (High & other.High)) != 0UL;

    /// <summary>Combines changes.</summary>
    public static PatchMask<TDestination> operator |(PatchMask<TDestination> a, PatchMask<TDestination> b)
        => new(a.Low | b.Low, a.High | b.High);

    /// <summary>Keeps represented changes common to both masks.</summary>
    public static PatchMask<TDestination> operator &(PatchMask<TDestination> a, PatchMask<TDestination> b)
        => new(a.Low & b.Low, a.High & b.High);

    /// <summary>Enumerates set positions in ascending order without allocating.</summary>
    public BitEnumerator GetEnumerator() => new(Low, High);

    /// <summary>Traverses the low word followed by the high word.</summary>
    public struct BitEnumerator
    {
        private ulong _low;
        private ulong _high;
        private ushort _current;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal BitEnumerator(ulong low, ulong high)
        {
            _low = low;
            _high = high;
            _current = 0;
        }

        /// <summary>Gets the current bit position.</summary>
        public readonly ushort Current => _current;

        /// <summary>Advances to the next set bit.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool MoveNext()
        {
            if (_low != 0UL)
            {
                int tz = BitOperations.TrailingZeroCount(_low);
                _low &= _low - 1UL;
                _current = (ushort)tz;
                return true;
            }
            if (_high != 0UL)
            {
                int tz = BitOperations.TrailingZeroCount(_high);
                _high &= _high - 1UL;
                _current = (ushort)(64 + tz);
                return true;
            }
            return false;
        }
    }
}

/// <summary>Reports the members changed by a patch.</summary>
public readonly record struct PatchResult<TDestination>(PatchMask<TDestination> Mask)
{
    /// <summary>Returns true if at least one assignment changed a value.</summary>
    public bool HasChanges
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => !Mask.IsEmpty;
    }

    /// <summary>Counts the set bits in the returned mask.</summary>
    public int ChangedCount => Mask.ChangedCount;

    /// <summary>Tests whether the named member changed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(MemberToken<TDestination> member) => Mask.Contains(member);
}
