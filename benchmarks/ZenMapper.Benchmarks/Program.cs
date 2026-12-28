using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Order;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Validators;
using ZenMapper.Benchmarks;

Console.WriteLine($"{RuntimeInformation.FrameworkDescription} {RuntimeInformation.OSDescription} " +
                  $"{RuntimeInformation.ProcessArchitecture}, server GC {GCSettings.IsServerGC}");
var target = $".NETCoreApp,Version=v{Environment.Version.ToString(2)}";
Type[] components = [typeof(Suite), typeof(ZenMapper.IMapper), typeof(ZenMapper.Internal.MapConversion), typeof(ZenMapper.ZenValidation.ZenValidatedMapperExtensions)];
foreach (var type in components)
{
    var actual = type.Assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
    Suite.Require(actual == target, $"{type.Assembly.GetName().Name} targets {actual}, expected {target}");
}
Suite.Require(Unsafe.SizeOf<GeoPointDto>() == 24, "GeoPointDto must have a 24-byte layout");
Suite.Require(typeof(Suite).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
    .Cast<DebuggableAttribute>().All(a => !a.IsJITOptimizerDisabled), "Build benchmarks in Release mode");
var suites = typeof(Suite).Assembly.GetTypes()
    .Where(t => !t.IsAbstract && typeof(Suite).IsAssignableFrom(t)).OrderBy(t => t.Name).ToArray();
var cases = suites.SelectMany(t => t.GetCustomAttributes<BenchmarkDotNet.Attributes.BenchmarkCategoryAttribute>(true))
    .SelectMany(a => a.Categories).ToHashSet();
foreach (var number in Enumerable.Range(1, 14))
    Suite.Require(cases.Contains($"M{number:00}"), $"Missing benchmark category M{number:00}");
var count = 0;
foreach (var type in suites)
{
    using var suite = Suite.Create(type);
    count += suite.Check(args is ["--allocations"]);
}
Console.WriteLine($"Verified {count} methods in {suites.Length} suites");
if (args is ["--validate-only"] or ["--allocations"]) return 0;
if (args is ["--paired"])
{
    Paired.Run();
    return 0;
}
var config = ManualConfig.Create(DefaultConfig.Instance)
    .WithOptions(ConfigOptions.DisableOptimizationsValidator)
    .AddValidator(new PackageOptimizationsValidator());
if (args is ["--round", var position, ..])
{
    if (!int.TryParse(position, out var round) || round is < 1 or > 6)
        throw new ArgumentException("Choose a benchmark round from 1 to 6.");
    config.WithOrderer(new RoundOrderer(round - 1));
    args = args[2..];
}
var results = BenchmarkSwitcher.FromTypes(suites).Run(args.Length == 0 ? ["--filter", "*"] : args, config).ToArray();
if (args.Contains("--list") || args.Contains("--help")) return 0;
return results.Length == 0 || results.Any(r => r.HasCriticalValidationErrors || r.Reports.Any(x => !x.Success)) ? 1 : 0;

internal sealed class RoundOrderer(int index) : DefaultOrderer
{
    public override IEnumerable<BenchmarkCase> GetExecutionOrder(
        ImmutableArray<BenchmarkCase> benchmarkCases, IEnumerable<BenchmarkLogicalGroupRule>? order = null)
    {
        var methods = base.GetExecutionOrder(benchmarkCases, order).ToArray();
        var offset = index / 2 * methods.Length / 3;
        var rotated = methods.Skip(offset).Concat(methods.Take(offset));
        return index % 2 == 0 ? rotated : rotated.Reverse();
    }
}

internal sealed class PackageOptimizationsValidator : IValidator
{
    public bool TreatsWarningsAsErrors => true;

    public async IAsyncEnumerable<ValidationError> ValidateAsync(ValidationParameters parameters)
    {
        await foreach (var error in JitOptimizationsValidator.FailOnError.ValidateAsync(parameters))
        {
            yield return error.Message.Split('\n')[0].TrimEnd() == "Assembly ZenMapper.Benchmarks which defines benchmarks references non-optimized ZMapper"
                ? new ValidationError(false, error.Message, error.BenchmarkCase)
                : error;
        }
    }
}
