using System.Globalization;
using BenchmarkDotNet.Attributes;
using ZenMapper.Internal;

namespace ZenMapper.Benchmarks;

internal static class Imports
{
    internal static readonly RawImportRow Valid = new("813", "15.51", "2", "USD");
    internal static readonly RawImportRow Invalid = Valid with { Price = "?" };

    private static readonly int First = MapErrorDescriptorRegistry.RegisterBlock([
        new(0, "Id", "Id", "invalid-id", "Invalid id"),
        new(1, "Price", "Price", "invalid-price", "Invalid price"),
        new(2, "Quantity", "Quantity", "invalid-quantity", "Invalid quantity")
    ]);

    internal static MapResult<ParsedImportRow> Parse(RawImportRow source)
    {
        var errors = new MapErrorBuffer(stackalloc MapErrorToken[3]);
        if (!long.TryParse(source.Id, CultureInfo.InvariantCulture, out var id)) errors.Add(First);
        if (!decimal.TryParse(source.Price, CultureInfo.InvariantCulture, out var price)) errors.Add(First + 1);
        if (!int.TryParse(source.Quantity, CultureInfo.InvariantCulture, out var quantity)) errors.Add(First + 2);
        return errors.HasErrors
            ? errors.ToFailureResult<ParsedImportRow>()
            : new(new ParsedImportRow(id, price, quantity, source.Currency));
    }
}

[BenchmarkCategory("M12", "Valid")]
public class TryMapBenchmarks : Suite<ParsedImportRow>
{
    [Benchmark(Baseline = true)] public override ParsedImportRow Manual() => Imports.Parse(Imports.Valid).Value;
    [Benchmark] public ParsedImportRow ZenMapper() => ZenProfileMaps.TryMapToParsedImportRow(Imports.Valid).Value;
    [Benchmark] public ParsedImportRow ZeroAlloc() => ZeroImports.TryMap(Imports.Valid).Value;
}

[BenchmarkCategory("M12", "Invalid")]
public class TryMapFailureBenchmarks : Suite<MapResult<ParsedImportRow>>
{
    [Benchmark(Baseline = true)] public override MapResult<ParsedImportRow> Manual() => Imports.Parse(Imports.Invalid);
    [Benchmark] public MapResult<ParsedImportRow> ZenMapper() => ZenProfileMaps.TryMapToParsedImportRow(Imports.Invalid);

    internal override void Compare(MapResult<ParsedImportRow> expected, MapResult<ParsedImportRow> actual, int step, string path)
    {
        Require(actual.ErrorCount == 1 && !actual.IsSuccess, path);
        var error = actual.GetError(0);
        Require(error.MemberPath == expected.GetError(0).MemberPath && error.ErrorCode == "invalid-price" && error.MemberId == 1, path);
    }
}
