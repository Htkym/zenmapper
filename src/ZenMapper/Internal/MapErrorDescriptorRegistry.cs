using System.Runtime.CompilerServices;

namespace ZenMapper.Internal;

/// <summary>Assigns process-local IDs to immutable blocks of mapping error metadata.</summary>
public static class MapErrorDescriptorRegistry
{
    private static readonly Lock Gate = new();
    private static MapErrorDescriptor[] s_items = CreateInitial();
    private static int s_count = 1;

    /// <summary>Provides a shared resolver for lazy results.</summary>
    public static readonly Func<int, MapErrorDescriptor> ResolveDelegate = Get;

    private static MapErrorDescriptor[] CreateInitial()
    {
        var arr = new MapErrorDescriptor[128];
        arr[0] = new MapErrorDescriptor(0, string.Empty, string.Empty, string.Empty, string.Empty);
        return arr;
    }

    /// <summary>Returns the first ID in the registered block. Zero denotes an empty block.</summary>
    public static int RegisterBlock(ReadOnlySpan<MapErrorDescriptor> descriptors)
    {
        if (descriptors.IsEmpty) return 0;
        lock (Gate)
        {
            int baseId = s_count;
            int required = baseId + descriptors.Length;
            if (required > s_items.Length)
            {
                var next = new MapErrorDescriptor[Math.Max(s_items.Length * 2, required)];
                Array.Copy(s_items, next, baseId);
                descriptors.CopyTo(next.AsSpan(baseId));
                Volatile.Write(ref s_items, next);
            }
            else
            {
                descriptors.CopyTo(s_items.AsSpan(baseId));
            }
            Volatile.Write(ref s_count, required);
            return baseId;
        }
    }

    /// <summary>Resolves a previously registered descriptor ID.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static MapErrorDescriptor Get(int descriptorId) => (uint)descriptorId < (uint)Volatile.Read(ref s_count)
        ? s_items[descriptorId] : throw new ArgumentOutOfRangeException(nameof(descriptorId));
}
