using System;
using System.Collections.Immutable;

namespace ZenMapper.SourceGenerator;

internal readonly struct EquatableArray<T>(ImmutableArray<T> array) : IEquatable<EquatableArray<T>>
    where T : IEquatable<T>
{
    public ImmutableArray<T> AsImmutableArray() => array.IsDefault ? ImmutableArray<T>.Empty : array;
    public ImmutableArray<T>.Enumerator GetEnumerator() => AsImmutableArray().GetEnumerator();
    public static implicit operator EquatableArray<T>(T[] items) => new(ImmutableArray.CreateRange(items));
    public int Length => array.IsDefault ? 0 : array.Length;
    public T this[int index] => array[index];

    public bool Equals(EquatableArray<T> other)
    {
        var a = AsImmutableArray();
        var b = other.AsImmutableArray();
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
        {
            if (!a[i].Equals(b[i])) return false;
        }
        return true;
    }

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        var a = AsImmutableArray();
        int hash = a.Length;
        for (int i = 0; i < a.Length; i++)
        {
            hash = unchecked((hash * 31) + a[i].GetHashCode());
        }
        return hash;
    }
}
