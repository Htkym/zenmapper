using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace ZenMapper.Benchmarks;

internal static class Paired
{
    [InlineArray(8)]
    private struct Window<T>
    {
        private T _element0;
    }

    private delegate void Batch<T>(int count, Span<T> output);

    internal static void Run()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        using var process = Process.GetCurrentProcess();
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
        {
            if ((process.ProcessorAffinity & 15) == 15) process.ProcessorAffinity = 15;
            Console.WriteLine($"Affinity: 0x{process.ProcessorAffinity:X}");
        }
        Console.WriteLine("Case,Iterations,ManualMedianNs,ManualIqrNs,ZenMapperMedianNs,ZenMapperIqrNs,BytesPerOp,ManualNs,ZenMapperNs");
        using var flatNewDto = new FlatNewDtoBenchmarks();
        Compare("M01", flatNewDto,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = flatNewDto.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = flatNewDto.ZenMapper(); });
        using var flatStruct = new FlatStructBenchmarks();
        Compare("M02", flatStruct,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = flatStruct.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = flatStruct.ZenMapper(); });
        using var propertyConversion = new PropertyConversionBenchmarks();
        Compare("M03", propertyConversion,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = propertyConversion.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = propertyConversion.ZenMapper(); });
        using var nestedFlattening = new NestedFlatteningBenchmarks();
        Compare("M04", nestedFlattening,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = nestedFlattening.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = nestedFlattening.ZenMapper(); });
        using var collection10 = new Collection10Benchmarks();
        Compare("M05", collection10,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = collection10.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = collection10.ZenMapper(); });
        using var collection1000 = new Collection1000Benchmarks();
        Compare("M06", collection1000,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = collection1000.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = collection1000.ZenMapper(); });
        using var valueCollection1000 = new ValueCollection1000Benchmarks();
        Compare("M06-value", valueCollection1000,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = valueCollection1000.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = valueCollection1000.ZenMapper(); });
        using var manualUpdate = new UpdateInPlaceBenchmarks();
        using var updateInPlace = new UpdateInPlaceBenchmarks();
        Compare("M07", updateInPlace,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = manualUpdate.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = updateInPlace.ZenMapper(); });
        using var patchUnchanged = new PatchUnchangedBenchmarks();
        Compare("M08", patchUnchanged,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = patchUnchanged.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = patchUnchanged.ZenMapper(); });
        using var patchChanged = new PatchChangedBenchmarks();
        Compare("M09", patchChanged,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = patchChanged.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = patchChanged.ZenMapper(); });
        using var validatedUnchanged = new ValidatedUnchangedBenchmarks();
        Compare("M08-validation", validatedUnchanged,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = validatedUnchanged.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = validatedUnchanged.ZenMapper(); });
        using var validatedChanged = new ValidatedChangedBenchmarks();
        Compare("M09-validation", validatedChanged,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = validatedChanged.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = validatedChanged.ZenMapper(); });
        using var manualBuffer = new BulkExistingBufferBenchmarks();
        using var bulkExistingBuffer = new BulkExistingBufferBenchmarks();
        Compare("M10", bulkExistingBuffer,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = manualBuffer.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = bulkExistingBuffer.ZenMapper(); });
        using var bulkNewArray = new BulkNewArrayBenchmarks();
        Compare("M10-array", bulkNewArray,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = bulkNewArray.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = bulkNewArray.ZenMapper(); });
        using var polymorphic = new PolymorphicBenchmarks();
        Compare("M11", polymorphic,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = polymorphic.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = polymorphic.ZenMapper(); });
        using var tryMap = new TryMapBenchmarks();
        Compare("M12-success", tryMap,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = tryMap.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = tryMap.ZenMapper(); });
        using var tryMapFailure = new TryMapFailureBenchmarks();
        Compare("M12-failure", tryMapFailure,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = tryMapFailure.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = tryMapFailure.ZenMapper(); });
        using var scopedIMapper = new ScopedIMapperBenchmarks();
        Compare("M13-order", scopedIMapper,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedIMapper.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedIMapper.ZenMapper(); });
        using var scopedStruct = new ScopedStructBenchmarks();
        Compare("M13-point", scopedStruct,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedStruct.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedStruct.ZenMapper(); });
        using var scopedConversion = new ScopedConversionBenchmarks();
        Compare("M13-conversion", scopedConversion,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedConversion.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedConversion.ZenMapper(); });
        using var scopedNested = new ScopedNestedBenchmarks();
        Compare("M13-nested", scopedNested,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedNested.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedNested.ZenMapper(); });
        using var scopedCollection10 = new ScopedCollection10Benchmarks();
        Compare("M13-lines10", scopedCollection10,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedCollection10.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedCollection10.ZenMapper(); });
        using var scopedCollection1000 = new ScopedCollection1000Benchmarks();
        Compare("M13-lines1000", scopedCollection1000,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedCollection1000.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedCollection1000.ZenMapper(); });
        using var scopedValueCollection = new ScopedValueCollectionBenchmarks();
        Compare("M13-points", scopedValueCollection,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedValueCollection.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedValueCollection.ZenMapper(); });
        using var scopedManualUpdate = new ScopedUpdateBenchmarks();
        using var scopedUpdate = new ScopedUpdateBenchmarks();
        Compare("M13-update", scopedUpdate,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedManualUpdate.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedUpdate.ZenMapper(); });
        using var scopedManualBuffer = new ScopedBufferBenchmarks();
        using var scopedBuffer = new ScopedBufferBenchmarks();
        Compare("M13-buffer", scopedBuffer,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedManualBuffer.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedBuffer.ZenMapper(); });
        using var scopedArray = new ScopedArrayBenchmarks();
        Compare("M13-array", scopedArray,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedArray.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedArray.ZenMapper(); });
        using var scopedPolymorphic = new ScopedPolymorphicBenchmarks();
        Compare("M13-derived", scopedPolymorphic,
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedPolymorphic.Manual(); },
            (n, output) => { for (int i = 0; i < n; i++) output[i & 7] = scopedPolymorphic.ZenMapper(); });
    }

    private static void Compare<T>(string name, Suite<T> suite, Batch<T> manual, Batch<T> zen)
    {
        Window<T> expected = default;
        Window<T> actual = default;
        var count = 1024;
        var warmup = Stopwatch.StartNew();
        do
        {
            var start = Stopwatch.GetTimestamp();
            manual(count, expected);
            zen(count, actual);
            if (Stopwatch.GetElapsedTime(start).TotalMilliseconds < 20) count *= 2;
        }
        while (warmup.ElapsedMilliseconds < 350);

        var left = new double[8];
        var right = new double[8];
        for (var pair = 0; pair < left.Length; pair++)
        {
            if (pair % 2 == 0)
            {
                left[pair] = Time(manual, count, expected, suite.Bytes);
                right[pair] = Time(zen, count, actual, suite.Bytes);
            }
            else
            {
                right[pair] = Time(zen, count, actual, suite.Bytes);
                left[pair] = Time(manual, count, expected, suite.Bytes);
            }

            if (suite.Destination != null)
            {
                Verify.Same(expected[0], actual[0], name);
                for (int i = 0; i < suite.Samples; i++)
                {
                    manual(1, expected);
                    zen(1, actual);
                    Verify.Same(expected[0], actual[0], name);
                }
                continue;
            }
            for (int i = 0; i < 8; i++)
            {
                if (suite is TryMapFailureBenchmarks)
                    suite.Compare(expected[i], actual[i], i, name);
                else
                    Verify.Same(expected[i], actual[i], name);
            }
        }

        Console.WriteLine($"{name},{count},{Statistics(left)},{Statistics(right)},{suite.Bytes},{string.Join(' ', left)},{string.Join(' ', right)}");
    }

    private static double Time<T>(Batch<T> run, int count, Span<T> output, int bytes)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        run(count, output);
        var elapsed = Stopwatch.GetTimestamp() - start;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Suite.Require(allocated == (long)count * bytes, $"Expected {bytes} B/op, measured {allocated} B in {count} calls");
        return elapsed * 1e9 / Stopwatch.Frequency / count;
    }

    private static string Statistics(double[] values)
    {
        var sorted = values.Order().ToArray();
        var median = (sorted[3] + sorted[4]) / 2;
        var iqr = (sorted[5] + sorted[6] - sorted[1] - sorted[2]) / 2;
        return $"{median:F3},{iqr:F3}";
    }
}
