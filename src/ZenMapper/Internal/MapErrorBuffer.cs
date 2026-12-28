using System.Buffers;
using System.Runtime.CompilerServices;

namespace ZenMapper.Internal;

public ref struct MapErrorBuffer
{
    private Span<MapErrorToken> _span;
    private MapErrorToken[]? _rented;
    private List<string?>? _messages;
    private int _count;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MapErrorBuffer(Span<MapErrorToken> initialBuffer)
    {
        _span = initialBuffer;
        _rented = null;
        _messages = null;
        _count = 0;
    }

    public readonly int Count => _count;
    public readonly bool HasErrors => _count > 0;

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

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void AddCustomMessage(int descriptorId, string message, int index0 = -1, int index1 = -1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(descriptorId);
        _messages ??= [];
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MapResult<TDestination> ToFailureResult<TDestination>()
    {
        int count = _count;
        if (count == 0) throw new InvalidOperationException("No errors were recorded.");
        if (count == 1 && _messages is null)
        {
            var first = _span[0];
            ReleasePool();
            return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate);
        }
        return ToFailureSlow<TDestination>(count);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private MapResult<TDestination> ToFailureSlow<TDestination>(int count)
    {
        var slice = _span[..count];
        var first = slice[0];
        MapErrorToken[]? rest = count > 1 ? slice[1..].ToArray() : null;
        var messages = _messages;
        ReleasePool();

        if (messages is null)
        {
            return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate, rest);
        }
        var dyn = new MapDynamicErrorPayload(rest, messages.ToArray());
        return new MapResult<TDestination>(in first, MapErrorDescriptorRegistry.ResolveDelegate, dyn);
    }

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
    }
}
