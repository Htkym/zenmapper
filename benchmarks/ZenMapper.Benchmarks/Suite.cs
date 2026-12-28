using System.Collections;
using System.Reflection;
using BenchmarkDotNet.Attributes;

namespace ZenMapper.Benchmarks;

[MemoryDiagnoser, MedianColumn, Q1Column, Q3Column]
public abstract class Suite : IDisposable
{
    internal abstract int Check(bool allocations);

    internal static Suite Create(Type type) => (Suite)Activator.CreateInstance(type)!;

    internal static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public virtual void Dispose() { }
}

public abstract class Suite<T> : Suite
{
    private static T? _sink;

    internal virtual int Bytes => 0;
    internal virtual int Samples => 1;
    internal virtual object? Destination => null;

    public abstract T Manual();

    [GlobalSetup]
    public void Setup()
    {
        if (this is not ColdSuite) _ = Maps.Z;
    }

    internal override int Check(bool allocations)
    {
        Setup();
        var methods = GetType().GetMethods().Where(m => m.IsDefined(typeof(BenchmarkAttribute))).ToArray();
        Require(methods.Any(m => m.Name == "ZenMapper"), $"Missing ZenMapper in {GetType().Name}");
        foreach (var method in methods)
        {
            var path = $"{GetType().Name}.{method.Name}";
            using var candidate = (Suite<T>)Create(GetType());
            var call = method.CreateDelegate<Func<T>>(candidate);
            var first = new T[Samples];
            for (var i = 0; i < 2 * Samples; i++)
            {
                var expected = Manual();
                var actual = call();
                candidate.Compare(expected, actual, i, path);
                if (candidate.Destination != null)
                    Require(ReferenceEquals(candidate.Destination, actual), $"{path} replaced the destination");
                else if (i < Samples)
                    first[i] = actual;
                else if (Bytes > 0 || this is ColdSuite)
                    Verify.Fresh(first[i - Samples], actual, path);
            }

            if (allocations && this is not ColdSuite)
            {
                var count = Bytes > 10000 ? 128 : 4096;
                _ = Measure(call, count);
                var total = Measure(call, count);
                if (method.Name != "AutoMapper") Console.WriteLine($"{path}  {(double)total / count:0.###} B/op");
                if (method.Name is "Manual" or "ZenMapper" or "ZenMapperConstructor")
                    Require(total == (long)count * Bytes, $"{path}: {total} bytes in {count} calls, expected {Bytes} B/op");
            }
        }
        return methods.Length;
    }

    internal virtual void Compare(T expected, T actual, int step, string path) => Verify.Same(expected, actual, path);

    private static long Measure(Func<T> call, int count)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++) _sink = call();
        return GC.GetAllocatedBytesForCurrentThread() - start;
    }
}

internal static class Verify
{
    internal static void Same(object? expected, object? actual, string path)
    {
        if (expected == null || actual == null || expected.GetType() != actual.GetType() ||
            expected is string || expected.GetType().IsValueType)
        {
            Suite.Require(Equals(expected, actual), $"{path}: expected {expected}, got {actual}");
            return;
        }

        if (expected is IList left && actual is IList right)
        {
            Suite.Require(left.Count == right.Count, $"{path} length: expected {left.Count}, got {right.Count}");
            for (var i = 0; i < left.Count; i++) Same(left[i], right[i], $"{path}[{i}]");
            return;
        }

        foreach (var property in expected.GetType().GetProperties())
            Same(property.GetValue(expected), property.GetValue(actual), $"{path}.{property.Name}");
    }

    internal static void Fresh(object? first, object? second, string path)
    {
        if (first is null or string || first.GetType().IsValueType) return;
        Suite.Require(!ReferenceEquals(first, second), $"{path} reused a destination");
        if (first is IList left && second is IList right)
        {
            for (var i = 0; i < left.Count; i++) Fresh(left[i], right[i], $"{path}[{i}]");
            return;
        }
        foreach (var property in first.GetType().GetProperties())
            Fresh(property.GetValue(first), property.GetValue(second), $"{path}.{property.Name}");
    }
}
