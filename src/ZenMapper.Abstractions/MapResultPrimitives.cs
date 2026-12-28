using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ZenMapper;

public sealed class MapErrorDescriptor
{
    public MapErrorDescriptor(
        ushort memberId,
        string memberName,
        string pathTemplate,
        string errorCode,
        string defaultMessage,
        byte pathArity = 0)
    {
        MemberId = memberId;
        MemberName = memberName;
        PathTemplate = pathTemplate;
        ErrorCode = errorCode;
        DefaultMessage = defaultMessage;
        PathArity = pathArity;

        if (pathArity == 1)
        {
            int open = pathTemplate.IndexOf("[{0}]", StringComparison.Ordinal);
            PathPrefix = open >= 0 ? pathTemplate[..open] : pathTemplate;
            PathSuffix = open >= 0 ? pathTemplate[(open + 5)..] : string.Empty;
        }
        else
        {
            PathPrefix = pathTemplate;
            PathSuffix = string.Empty;
        }
    }

    public ushort MemberId { get; }
    public byte PathArity { get; }
    public string MemberName { get; }
    public string PathTemplate { get; }
    public string PathPrefix { get; }
    public string PathSuffix { get; }
    public string ErrorCode { get; }
    public string DefaultMessage { get; }
}

[StructLayout(LayoutKind.Sequential)]
public readonly record struct MapErrorToken(
    int DescriptorId,
    int Index0 = -1,
    int Index1 = -1,
    int DynamicSlot = -1);

internal sealed class MapDynamicErrorPayload(
    MapErrorToken[]? restTokens,
    string?[]? customMessages)
{
    public MapErrorToken[]? RestTokens { get; } = restTokens;
    public string?[]? CustomMessages { get; } = customMessages;
}

public readonly struct MapError
{
    private readonly MapErrorToken _token;
    private readonly MapErrorDescriptor _descriptor;
    private readonly MapDynamicErrorPayload? _dynamic;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal MapError(in MapErrorToken token, MapErrorDescriptor descriptor, MapDynamicErrorPayload? dynamicPayload)
    {
        _token = token;
        _descriptor = descriptor;
        _dynamic = dynamicPayload;
    }

    public MapErrorToken Token => _token;
    public ushort MemberId => _descriptor.MemberId;
    public string MemberName => _descriptor.MemberName;
    public string ErrorCode => _descriptor.ErrorCode;

    public string MemberPath
    {
        get
        {
            if (_descriptor.PathArity == 0) return _descriptor.PathTemplate;
            if (_descriptor.PathArity == 1) return $"{_descriptor.PathPrefix}[{_token.Index0}]{_descriptor.PathSuffix}";
            return string.Format(_descriptor.PathTemplate, _token.Index0, _token.Index1);
        }
    }

    public string Message
    {
        get
        {
            if (_token.DynamicSlot >= 0 && _dynamic?.CustomMessages is { } msgs &&
                (uint)_token.DynamicSlot < (uint)msgs.Length && msgs[_token.DynamicSlot] is { } msg)
            {
                return msg;
            }
            return _descriptor.DefaultMessage;
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
public readonly struct MapResult<TDestination>
{
    private readonly TDestination? _value;
    private readonly MapErrorToken _firstError;
    private readonly object? _payload;
    private readonly Func<int, MapErrorDescriptor>? _resolver;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public MapResult(TDestination value)
    {
        _value = value;
        _firstError = default;
        _payload = null;
        _resolver = null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal MapResult(in MapErrorToken firstError, Func<int, MapErrorDescriptor> resolver, object? payload = null)
    {
        _value = default;
        _firstError = firstError;
        _payload = payload;
        _resolver = resolver;
    }

    public bool IsSuccess
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _firstError.DescriptorId == 0;
    }

    public TDestination Value
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (!IsSuccess) ThrowFailed();
            return _value!;
        }
    }

    public int ErrorCount
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            if (_firstError.DescriptorId == 0) return 0;
            if (_payload is null) return 1;
            if (_payload is MapErrorToken[] arr) return 1 + arr.Length;
            var dyn = (MapDynamicErrorPayload)_payload;
            return 1 + (dyn.RestTokens?.Length ?? 0);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetValue([MaybeNullWhen(false)] out TDestination value)
    {
        value = _value;
        return IsSuccess;
    }

    public MapError GetError(int index)
    {
        if (!IsSuccess && _resolver is not null)
        {
            var dyn = _payload as MapDynamicErrorPayload;
            if (index == 0) return new MapError(in _firstError, _resolver(_firstError.DescriptorId), dyn);
            var rest = _payload as MapErrorToken[] ?? dyn?.RestTokens;
            if (rest is not null && (uint)(index - 1) < (uint)rest.Length)
            {
                ref readonly var tok = ref rest[index - 1];
                return new MapError(in tok, _resolver(tok.DescriptorId), dyn);
            }
        }
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    public IReadOnlyDictionary<string, string[]> ToErrorDictionary()
    {
        int count = ErrorCount;
        if (count == 0) return EmptyErrors.Instance;
        var temp = new Dictionary<string, List<string>>(count, StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            var err = GetError(i);
            var path = err.MemberPath;
            if (!temp.TryGetValue(path, out var list)) temp[path] = list = new List<string>(1);
            list.Add(err.Message);
        }
        var dict = new Dictionary<string, string[]>(temp.Count, StringComparer.Ordinal);
        foreach (var kv in temp) dict[kv.Key] = kv.Value.ToArray();
        return dict;
    }

    [DoesNotReturn]
    private void ThrowFailed() => throw new MappingException(GetError(0));

    private static class EmptyErrors
    {
        public static readonly IReadOnlyDictionary<string, string[]> Instance =
            System.Collections.ObjectModel.ReadOnlyDictionary<string, string[]>.Empty;
    }
}

public sealed class MappingException(MapError firstError)
    : Exception($"Mapping failed at '{firstError.MemberPath}' ({firstError.ErrorCode}): {firstError.Message}")
{
    public MapError FirstError { get; } = firstError;
}
