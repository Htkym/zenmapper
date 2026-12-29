using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using CsCheck;
using ZenMapper.Internal;

namespace ZenMapper.Tests;

public sealed class Contracts
{
    [Theory]
    [InlineData("{}", false, null)]
    [InlineData("""{"Name":null}""", true, null)]
    [InlineData("""{"Name":"A"}""", true, "A")]
    public void PatchJsonPreservesOmissionNullAndValue(string json, bool specified, string? value)
    {
        var info = JsonModel.Default.Request;
        var request = JsonSerializer.Deserialize(json, info)!;
        Assert.Equal(json, JsonSerializer.Serialize(request, info));
        Func<string?> read = request.Name.GetValueOrDefault;
        Assert.Equal(value, read());
        Assert.Equal(specified ? value : "fallback", request.Name.GetValueOrDefault("fallback"));
        if (specified) Assert.Equal(value, request.Name.Value);
        else Assert.Throws<InvalidOperationException>(() => request.Name.Value);
        Assert.Equal(specified && value is null, request.Name.IsNull);
    }

    [Fact]
    public void TypedBitsUseBothWordsAndOverflowConservatively()
    {
        Assert.Equal(16, Unsafe.SizeOf<PatchMask<Request>>());
        Gen.Select(Gen.Int[0, 127], Gen.Int[0, 127]).Sample((i, j) =>
        {
            var a = new MemberToken<Request>((ushort)i, "A");
            var b = new MemberToken<Request>((ushort)j, "B");
            var mask = a.Mask | b.Mask;
            var expected = new[] { a.Id, b.Id }.Distinct().Order().ToArray();
            var seen = new List<ushort>();
            foreach (var bit in mask) seen.Add(bit);
            return mask.ChangedCount == expected.Length && seen.SequenceEqual(expected)
                && mask.Contains(a) && mask.Contains(b) && a.Mask.Intersects(b.Mask) == (i == j);
        });
        Assert.True(PatchMask<Request>.FromBit(128).Overflowed);
        Assert.True((PatchMask<Request>.FromBit(128) | PatchMask<Request>.FromBit(1)).Contains(new(200, "Large")));
    }

    [Fact]
    public void FailureTokensSurvivePoolReuse()
    {
        Assert.Equal(16, Unsafe.SizeOf<MapErrorToken>());
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<MapErrorToken>());
        int id = MapErrorDescriptorRegistry.RegisterBlock([
            new(0, "Code", "Rows[{0}].Code", "invalid", "bad code", 1),
            new(1, "Item", "Rows[{0}].Items[{1}]", "missing", "missing item", 2)
        ]);
        Gen.Int[0, 40].Sample(n =>
        {
            var result = Import(id, n);
            _ = Import(id, 40);
            if (result.IsSuccess != (n == 0) || result.ErrorCount != n) return false;
            for (var i = 0; i < n; i++)
            {
                var error = result.GetError(i);
                if (error.Token != new MapErrorToken(id + i % 2, i, i + 1) ||
                    error.MemberPath != (i % 2 == 0 ? $"Rows[{i}].Code" : $"Rows[{i}].Items[{i + 1}]")) return false;
            }
            return true;
        });
        for (var i = 0; i < 100; i++) _ = Import(id, i % 2);
        var start = GC.GetAllocatedBytesForCurrentThread();
        int errors = 0;
        for (var i = 0; i < 1000; i++) errors += Import(id, i % 2).ErrorCount;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.Equal(500, errors);
        Assert.Equal(0, bytes);
    }

    [Fact]
    public void MessagesAreFormattedOnDemand()
    {
        var id = MapErrorDescriptorRegistry.RegisterBlock([new(0, "Code", "Code", "invalid", "bad code")]);
        var buffer = new MapErrorBuffer(stackalloc MapErrorToken[1]);
        buffer.Add(id);
        buffer.AddCustomMessage(id, "custom");
        var result = buffer.ToFailureResult<int>();
        Assert.Equal(["bad code", "custom"], result.ToErrorDictionary()["Code"]);
        Assert.Throws<MappingException>(() => result.Value);
        Assert.Throws<ArgumentOutOfRangeException>(() => result.GetError(2));
    }

    private static MapResult<int> Import(int id, int n)
    {
        var buffer = new MapErrorBuffer(stackalloc MapErrorToken[16]);
        for (var i = 0; i < n; i++) buffer.Add(id + i % 2, i, i + 1);
        return buffer.HasErrors ? buffer.ToFailureResult<int>() : new(42);
    }
}

public record Request([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] PatchValue<string> Name);

[JsonSerializable(typeof(Request))]
[JsonSerializable(typeof(string))]
internal partial class JsonModel : JsonSerializerContext;
