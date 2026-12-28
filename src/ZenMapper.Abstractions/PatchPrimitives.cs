using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Text.Json.Serialization;

namespace ZenMapper;

public enum PatchState : byte
{
    Unspecified = 0,
    Null = 1,
    Value = 2
}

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

    public static PatchValue<T> Unspecified => default;

    public static PatchValue<T> Null => new(default, PatchState.Null);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static PatchValue<T> From(T? value)
        => value is null ? Null : new(value, PatchState.Value);

    public PatchState State => _state;
    public bool IsSpecified => _state != PatchState.Unspecified;
    public bool IsNull => _state == PatchState.Null;
    public bool HasNonNullValue => _state == PatchState.Value;

    public T? Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _state == PatchState.Unspecified
            ? throw new InvalidOperationException("Cannot read Value of an Unspecified PatchValue.")
            : _value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T? GetValueOrDefault(T? defaultValue = default)
        => _state == PatchState.Unspecified ? defaultValue : _value;

    public static implicit operator PatchValue<T>(T? value) => From(value);

    public bool Equals(PatchValue<T> other)
        => _state == other._state &&
           (_state != PatchState.Value || EqualityComparer<T?>.Default.Equals(_value, other._value));

    public override bool Equals(object? obj) => obj is PatchValue<T> other && Equals(other);

    public override int GetHashCode()
        => _state == PatchState.Value ? HashCode.Combine(_state, _value) : (int)_state;

    public static bool operator ==(PatchValue<T> left, PatchValue<T> right) => left.Equals(right);
    public static bool operator !=(PatchValue<T> left, PatchValue<T> right) => !left.Equals(right);
}

public sealed class PatchValueJsonConverter<T> : JsonConverter<PatchValue<T>>
{
    public override bool HandleNull => true;

    public override PatchValue<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return PatchValue<T>.Null;
        }

        var inner = JsonSerializer.Deserialize(ref reader, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
        return PatchValue<T>.From(inner);
    }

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

    public static void Register<T>()
    {
        lock (Converters)
        {
            Converters.TryAdd(typeof(PatchValue<T>), new PatchValueJsonConverter<T>());
        }
    }

    public override bool CanConvert(Type typeToConvert)
    {
        lock (Converters)
        {
            return Converters.ContainsKey(typeToConvert);
        }
    }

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

public readonly record struct MemberToken<TDestination>(ushort Id, string Name)
{
    public PatchMask<TDestination> Mask => PatchMask<TDestination>.FromBit(Id);
}

public readonly record struct PatchMask<TDestination>(ulong Low, ulong High = 0UL)
{
    public PatchMask(ulong Low, ulong High, bool Overflowed) : this(
        Overflowed ? ulong.MaxValue : Low, Overflowed ? ulong.MaxValue : High)
    { }

    public bool Overflowed => (Low & High) == ulong.MaxValue;
    public static PatchMask<TDestination> None => default;
    public static PatchMask<TDestination> All => new(ulong.MaxValue, ulong.MaxValue);

    public bool IsEmpty
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => (Low | High) == 0UL;
    }

    public int ChangedCount
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => BitOperations.PopCount(Low) + BitOperations.PopCount(High);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static PatchMask<TDestination> FromBit(ushort bit)
        => bit < 64
            ? new(1UL << bit, 0UL)
            : bit < 128
                ? new(0UL, 1UL << (bit - 64))
                : All;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(MemberToken<TDestination> member)
        => member.Id < 64
            ? (Low & (1UL << member.Id)) != 0UL
            : member.Id < 128
                ? (High & (1UL << (member.Id - 64))) != 0UL
                : Overflowed;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Intersects(PatchMask<TDestination> other)
        => ((Low & other.Low) | (High & other.High)) != 0UL;

    public static PatchMask<TDestination> operator |(PatchMask<TDestination> a, PatchMask<TDestination> b)
        => new(a.Low | b.Low, a.High | b.High);

    public static PatchMask<TDestination> operator &(PatchMask<TDestination> a, PatchMask<TDestination> b)
        => new(a.Low & b.Low, a.High & b.High);

    public BitEnumerator GetEnumerator() => new(Low, High);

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

        public readonly ushort Current => _current;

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

public readonly record struct PatchResult<TDestination>(PatchMask<TDestination> Mask)
{
    public bool HasChanges
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => !Mask.IsEmpty;
    }

    public int ChangedCount => Mask.ChangedCount;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(MemberToken<TDestination> member) => Mask.Contains(member);
}
