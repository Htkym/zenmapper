using System.Buffers;
using System.Runtime.CompilerServices;

namespace ZenMapper.Internal;

/// <summary>Collects ordered failures in caller-owned storage and rents space only when needed.</summary>
public ref struct MapErrorBuffer
{
    private Span<MapErrorToken> _span;
    private MapErrorToken[]? _rented;
    private List<string?>? _messages;
    private string? _firstMessage;
    private int _count;

    /// <summary>Starts with a span that remains valid until the buffer is consumed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MapErrorBuffer(Span<MapErrorToken> initialBuffer)
    {
        _span = initialBuffer;
        _rented = null;
        _messages = null;
        _count = 0;
    }

    /// <summary>Gets the number of recorded failures.</summary>
    public readonly int Count => _count;
    /// <summary>Returns true once a conversion has failed.</summary>
    public readonly bool HasErrors => _count > 0;

    /// <summary>Records a descriptor and up to two collection indexes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Add(int descriptorId, int index0 = -1, int index1 = -1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(descriptorId);
        int idx = _count;
        if ((uint)idx < (uint)_span.Length)
        {
            _span[idx] = new MapErrorToken(descriptorId, index0, index1);
            _count = idx + 1;
            return;
        }
        GrowAndAdd(new MapErrorToken(descriptorId, index0, index1));
    }

    /// <summary>Stores a message supplied by a custom converter.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void AddCustomMessage(int descriptorId, string message, int index0 = -1, int index1 = -1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(descriptorId);
        if (_count == 0)
        {
            Add(descriptorId, index0, index1);
            _firstMessage = message;
            _span[0] = new(descriptorId, index0, index1, 0);
            return;
        }
        _messages ??= _firstMessage == null ? [] : [_firstMessage];
        int slot = _messages.Count;
        _messages.Add(message);
        var tok = new MapErrorToken(descriptorId, index0, index1, slot);
        if ((uint)_count < (uint)_span.Length)
        {
            _span[_count++] = tok;
            return;
        }
        GrowAndAdd(in tok);
    }

    /// <summary>Rebases nested descriptor IDs onto the parent member path.</summary>
    public void AddNested<T>(MapResult<T> result, int descriptorOffset)
    {
        for (var i = 0; i < result.ErrorCount; i++)
        {
            var error = result.GetError(i);
            var token = error.Token;
            var id = token.DescriptorId + descriptorOffset;
            if (token.DynamicSlot < 0) Add(id, token.Index0, token.Index1);
            else AddCustomMessage(id, error.Message, token.Index0, token.Index1);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void GrowAndAdd(scoped in MapErrorToken token)
    {
        int nextLen = Math.Max(_span.Length * 2, 16);
        var next = ArrayPool<MapErrorToken>.Shared.Rent(nextLen);
        _span[.._count].CopyTo(next);
        if (_rented is not null)
        {
            ArrayPool<MapErrorToken>.Shared.Return(_rented, clearArray: false);
        }
        _rented = next;
        _span = next;
        _span[_count++] = token;
    }

    /// <summary>Consumes a nonempty buffer and returns any rented storage.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MapResult<TDestination> ToFailureResult<TDestination>()
    {
        int count = _count;
        if (count == 0) throw new InvalidOperationException("No errors were recorded.");
        if (count == 1 && _messages is null)
        {
            var first = _span[0];
            var message = _firstMessage;
            ReleasePool();
            return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate, message);
        }
        return ToFailureSlow<TDestination>(count);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private MapResult<TDestination> ToFailureSlow<TDestination>(int count)
    {
        var slice = _span[..count];
        var first = slice[0];
        MapErrorToken[]? rest = count > 1 ? slice[1..].ToArray() : null;
        var messages = _messages ?? (_firstMessage == null ? null : [_firstMessage]);
        ReleasePool();

        if (messages is null)
        {
            return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate, rest);
        }
        var dyn = new MapDynamicErrorPayload(rest, messages.ToArray());
        return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate, dyn);
    }

    /// <summary>Discards pending errors and releases any rented array.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void ReleasePool()
    {
        if (_rented is not null)
        {
            ArrayPool<MapErrorToken>.Shared.Return(_rented, clearArray: false);
            _rented = null;
            _span = default;
        }
        _count = 0;
        _messages = null;
        _firstMessage = null;
    }
}
