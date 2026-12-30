using System;
using System.Collections.Generic;
using System.Linq;

namespace ZenMapper.SourceGenerator;

internal sealed partial class DirectMapEmitter(Code code, Route route)
{
    private const int EagerOptimizationThreshold = 6;
    private const string SourceGuard = "if (source is null) ThrowSourceNull();";
    private const string DestinationGuard = "if (destination is null) ThrowDestinationNull();";
    private readonly TypeMapPlanModel map = route.Map;
    private readonly MemberBindingPlan[] members = route.Map.Bindings.AsImmutableArray().Where(b => b.Kind != BindingKind.Ignored).ToArray();

    public static string Emit(ProfilePlan profile, Route[] routes)
    {
        var code = new Code(profile.Namespace, profile.Imports);
        var visibility = profile.Public ? "public" : "internal";
        code.Open($"{visibility} static partial class {profile.Name}Maps");
        code.Line("[global::System.Diagnostics.CodeAnalysis.DoesNotReturn]");
        code.Line("private static void ThrowSourceNull() => throw new global::System.ArgumentNullException(\"source\");");
        if (routes.Any(r => r.Map.CanUpdate || r.Map.Patch))
        {
            code.Line("[global::System.Diagnostics.CodeAnalysis.DoesNotReturn]");
            code.Line("private static void ThrowDestinationNull() => throw new global::System.ArgumentNullException(\"destination\");");
        }
        var converters = routes.SelectMany(r => r.Map.Bindings.AsImmutableArray()).Select(b => b.PatchType).OfType<string>().Distinct().ToArray();
        if (converters.Length > 0)
        {
            code.Line("[global::System.Runtime.CompilerServices.ModuleInitializer]");
            code.Open("internal static void RegisterPatchConverters()");
            foreach (var type in converters) code.Line($"global::ZenMapper.PatchValueJsonConverterFactory.Register<{type}>();");
            code.Close();
        }
        foreach (var route in routes)
        {
            var emitter = new DirectMapEmitter(code, route);
            emitter.EmitMap();
            emitter.EmitCollections();
            if (route.Map.Projection) emitter.EmitProjection();
            if (route.Map.TryMap) emitter.EmitTryMap();
            if (route.Map.Patch)
            {
                emitter.EmitPatch(false);
                emitter.EmitPatch(true);
                if (route.Map.TryMap) emitter.EmitPatch(false, true);
            }
        }
        code.Close();
        foreach (var route in routes) if (route.Map.Projection) Projector(code, route);
        return code.ToString();
    }

    private void EmitMap()
    {
        var optimize = map.Strategy == MappingStrategy.MemberInitializer && members.Length >= EagerOptimizationThreshold;
        OpenDirectMethod(map.Target, "MapTo", optimize ? Code.OptimizeAndInline : Code.Inline);
        foreach (var key in map.Includes.AsImmutableArray().Select((pair, i) => (Pair: pair, Index: i)))
        {
            var child = route.Dependencies[key.Pair];
            code.Line($"if (source is {key.Pair.Source} derived{key.Index}) return {child.Prefix}MapTo{child.Name}(derived{key.Index}{route.ArgumentsFor(child)});");
        }
        if (map.Strategy == MappingStrategy.Bitwise)
            code.Line($"return global::System.Runtime.CompilerServices.Unsafe.BitCast<{map.Source}, {map.Target}>(source);");
        else if (map.Strategy == MappingStrategy.MemberInitializer)
        {
            Initialize("source");
            code.Line("return destination;");
        }
        else if (map.Converter != null)
            code.Line($"return {route.Service(map.Converter)}.Convert(in source);");
        else if (map.Convert != null)
            code.Line(map.Convert.StartsWith("{", StringComparison.Ordinal) ? map.Convert : $"return {map.Convert};");
        else if (map.Abstract)
            code.Line("throw new InvalidOperationException(\"Unregistered derived mapping.\");");
        else if (map.TryMap)
            code.Line($"return TryMapTo{route.Name}(in source{route.Arguments}).Value;");
        else
            Construct();
        code.Close();
        if (map.CanUpdate)
        {
            OpenDirectMethod("void", "MapInto", Code.Inline, $", {map.Target} destination", ", destination");
            code.Line(DestinationGuard);
            if (map.TryMap) Preflight(null);
            if (map.Before != null) code.Line(map.Before + ";");
            foreach (var b in PrepareUpdates()) Assign(b);
            if (map.After != null) code.Line(map.After + ";");
            code.Close();
        }
    }

    private void OpenDirectMethod(string result, string prefix, string? implementation, string parameters = "", string arguments = "",
        string generics = "", string constraint = "")
    {
        var name = prefix + route.Name + generics;
        var signature = $"{route.Visibility} static {result} {name}";
        var inputs = $"{map.Source} source{parameters}{route.Parameters}";
        var operation = prefix switch
        {
            "MapTo" => "Maps the source",
            "MapInto" => "Updates the existing destination",
            "TryMapTo" => "Checks conversions before constructing the result",
            "TryPatch" => "Checks conversions before applying changes and skips omitted fields",
            _ when generics.Length > 0 => "Skips omitted fields and restores changes if the guard rejects them",
            _ => "Applies changed values and skips omitted fields"
        };
        var summary = $"{operation} using the rules in {route.Owner.Name}.";
        if (!map.ValueSource)
        {
            code.Summary(summary);
            code.Line(Code.Inline);
            code.Line($"{signature}(in {inputs}){constraint} => {name}(source{arguments}{route.Arguments});");
        }
        code.Summary(summary);
        if (implementation != null) code.Line(implementation);
        code.Open($"{signature}({(map.ValueSource ? "in " : "")}{inputs}){constraint}");
        CheckSource();
    }

    private void CheckSource()
    {
        if (!map.ValueSource) code.Line(SourceGuard);
    }

    private void Initialize(string input)
    {
        var ctor = map.Construct ?? $"new {map.Target}()";
        code.Line($"{map.Target} destination = {ctor};");
        foreach (var b in members) code.Line($"destination.{b.Name.Id()} = {input}.{b.Name.Id()};");
    }

    private void Construct(bool fallible = false)
    {
        var arguments = members.Where(b => b.Argument >= 0).OrderBy(b => b.Argument).ToArray();
        if (arguments.Any(b => b.Required))
            foreach (var b in arguments) code.Line($"{Type(b)} arg{b.Argument} = {Value(b)};");
        string Read(MemberBindingPlan b) => b.Argument >= 0 && arguments.Any(x => x.Required) ? "arg" + b.Argument : Value(b);
        var ctor = map.Construct ?? $"new {map.Target}({string.Join(", ", arguments.Select(Read))})";
        var remaining = members.Where(b => b.Argument < 0 || b.Required).ToArray();
        var needsStatements = map.Before != null || remaining.Any(b => b.Service != null || b.Condition != null ||
            b.Precondition != null || b.PatchType != null);
        var initial = remaining.Where(b => map.Construct == null && (b.InitOnly || b.Required ||
            !needsStatements)).ToArray();
        var setters = remaining.Except(initial).ToArray();
        if (initial.Length != 0)
            ctor += " { " + string.Join(", ", initial.Select(b => b.Name.Id() + " = " + Read(b))) + " }";
        if (setters.Length == 0 && map.Before == null && map.After == null)
        {
            code.Line(fallible ? $"return new({ctor});" : $"return {ctor};");
            return;
        }
        code.Line($"{map.Target} destination = {ctor};");
        if (map.Before != null) code.Line(map.Before + ";");
        foreach (var b in setters) Assign(b);
        if (map.After != null) code.Line(map.After + ";");
        code.Line(fallible ? "return new(destination);" : "return destination;");
    }

    private MemberBindingPlan[] PrepareUpdates()
    {
        if (!route.HasEnumSwitch) return members;
        return members.Select(b =>
        {
            if (b.ErrorCode != null || map.TryMap && route.NestedFailure(b) ||
                b.Enum?.Arms == null && (b.Nested == null || !route.Dependencies[b.Nested].HasEnumSwitch)) return b;
            string? field = null;
            string? enabled = null;
            if (b.PatchType != null)
            {
                field = $"field{b.Bit}";
                var input = b.Precondition == null ? b.Expression : $"({b.Precondition}) ? ({b.Expression}) : default";
                code.Line($"var {field} = {input};");
                enabled = $"enabled{b.Bit}";
                code.Line($"bool {enabled} = {field}.IsSpecified;");
            }
            else if (b.Precondition != null)
            {
                enabled = $"enabled{b.Bit}";
                code.Line($"bool {enabled} = {b.Precondition};");
            }
            var candidate = Value(b, field);
            if (enabled != null) candidate = $"{enabled} ? {candidate} : default!";
            code.Line($"{Type(b)} converted{b.Bit} = {candidate};");
            return b with
            {
                Kind = BindingKind.Direct,
                Expression = $"converted{b.Bit}",
                Precondition = enabled,
                PatchType = null,
                Enum = null,
                Nested = null,
                Fallback = null,
                SourceNullable = false
            };
        }).ToArray();
    }

    private void Assign(MemberBindingPlan b, bool patch = false, bool guarded = false)
    {
        if (!patch && !map.TryMap && b is
            {
                SourceNullable: true, Nullable: true, ValueType: false, Fallback: null,
                PatchType: null, Precondition: null, Condition: null
            } && (b.Kind == BindingKind.Nested || b is { Kind: BindingKind.Flattened, Access: not null }))
        {
            var item = $"present{b.Bit}";
            var path = b.Kind == BindingKind.Flattened ? b.Access : null;
            var rhs = path == null
                ? Value(b with { Expression = item, SourceNullable = false })
                : $"{item}.{path.Member}";
            code.Line($"if (({path?.Receiver ?? b.Expression}) is {{ }} {item}) destination.{b.Name.Id()} = {rhs};");
            code.Line($"else destination.{b.Name.Id()} = default;");
            return;
        }
        if (b.Precondition != null) code.Open($"if ({b.Precondition})");
        string? field = null;
        if (b.PatchType != null)
        {
            field = b.StablePatch ? b.Expression : $"field{b.Bit}";
            if (!b.StablePatch) code.Line($"var {field} = {b.Expression};");
            code.Open($"if ({field}.IsSpecified)");
        }
        var value = Value(b, field);
        if (b.Condition != null || patch)
        {
            if (b.PatchType == null) code.Open("");
            code.Line($"{Type(b)} candidate = {value};");
            if (b.Condition != null) code.Open($"if ({b.Condition})");
            if (patch) CompareAndSet(b, guarded);
            else code.Line($"destination.{b.Name.Id()} = candidate;");
            if (b.Condition != null) code.Close();
            if (b.PatchType == null) code.Close();
        }
        else code.Line($"destination.{b.Name.Id()} = {value};");
        if (b.PatchType != null) code.Close();
        if (b.Precondition != null) code.Close();
    }

    private static string Type(MemberBindingPlan b) => b.Type + (b.Nullable && !b.ValueType ? "?" : "");

    private string Value(MemberBindingPlan b, string? field = null)
    {
        if (map.TryMap && route.NestedFailure(b)) return "nestedValue" + b.Bit;
        if (b.Kind == BindingKind.Numeric && b.SourceNullable)
            return $"(numeric{b.Bit}.HasValue ? parsed{b.Bit} : {b.Fallback ?? $"default({b.Type})"})";
        if (b.ErrorCode != null && b.Enum == null) return "parsed" + b.Bit + (b.ValueType ? "" : "!");
        var expr = b.Expression;
        if (b.Service != null) expr = route.Service(b.Service) + ".Resolve(in source, destination)";
        if (b.PatchType != null)
        {
            var patch = field ?? $"({expr})";
            if (b.ValueType && (b.Nullable || b.Fallback != null || b.Enum != null || b.Nested != null))
            {
                var value = field ?? $"patch{b.Bit}";
                var test = field == null ? $"({patch} is var {value} && {value}.HasNonNullValue)" : $"{value}.HasNonNullValue";
                var nullableValue = b.SourceNullable && (b.Enum != null || b.Nested != null && route.Dependencies[b.Nested].Map.ValueSource);
                var present = value + ".GetValueOrDefault()" + (nullableValue ? ".GetValueOrDefault()" : "");
                if (b.Nested != null || b.Enum != null)
                    present = Value(b with { Expression = present, PatchType = null, SourceNullable = false });
                return $"({test} ? {present} : {b.Fallback ?? $"default({b.Type})"})";
            }
            expr = patch + ".GetValueOrDefault()";
        }
        if (b.Enum != null)
            expr = b.ErrorCode == null ? b.Enum.Apply(expr, b.SourceNullable) :
                b.SourceNullable ? $"parsed{b.Bit}" : $"parsed{b.Bit}.GetValueOrDefault()";
        if (b.Kind == BindingKind.CopyCollection) expr = $"({expr}){(b.SourceNullable ? "?" : "")}.{b.Parse}()";
        if (b.Nested is { } key)
        {
            var child = route.Dependencies[key];
            var source = b.SourceNullable ? $"nested{b.Bit}" : expr;
            var method = child.Prefix + "MapTo" + child.Name;
            var arguments = route.ArgumentsFor(child);
            var mapped = b.Kind switch
            {
                BindingKind.List => $"{method}List({source}{arguments})",
                BindingKind.Array => $"{method}Array({source}{arguments})",
                BindingKind.Dictionary => $"{source}.ToDictionary(static pair => pair.Key, pair => {method}(pair.Value{arguments}))",
                BindingKind.Enumerable => $"{source}.Select(item => {method}(item{arguments})).ToList()",
                BindingKind.EnumerableToArray => $"{source}.Select(item => {method}(item{arguments})).ToArray()",
                _ => $"{method}({source}{arguments})"
            };
            var empty = b.ValueType ? $"default({b.Underlying}?)" : "default";
            expr = b.SourceNullable ? $"(({expr}) is {{ }} {source} ? {mapped} : {empty})" : mapped;
        }
        if (b.Fallback != null && (b.SourceNullable || !b.ValueType)) expr = $"(({expr}) ?? {b.Fallback})";
        else if (!b.Nullable && b.SourceNullable && b.ValueType) expr = $"(({expr}) ?? default)";
        else if (!b.Nullable && !b.ValueType && (b.SourceNullable || b.PatchType != null)) expr = $"({expr})!";
        return expr;
    }

    private void EmitCollections()
    {
        var s = map.Source;
        var t = map.Target;
        var access = route.Visibility;
        var suffix = route.Parameters;
        var call = $"MapTo{route.Name}(items[i]{route.Arguments})";
        code.Summary($"Maps the input list in order using {route.Owner.Name}.");
        code.Line(Code.Inline);
        code.Open($"{access} static List<{t}> MapTo{route.Name}List(List<{s}> source{suffix})");
        code.Line(SourceGuard);
        code.Line($"var result = new List<{t}>(source.Count);");
        code.Line($"ReadOnlySpan<{s}> items = CollectionsMarshal.AsSpan(source);");
        if (map.Strategy != MappingStrategy.Standard)
        {
            code.Line("CollectionsMarshal.SetCount(result, items.Length);");
            if (map.Strategy == MappingStrategy.MemberInitializer)
            {
                code.Line("var output = CollectionsMarshal.AsSpan(result).Slice(0, items.Length);");
                code.Open("for (int i = 0; i < items.Length; i++)");
                code.Line("var item = items[i];");
                code.Line("if (item is null) ThrowSourceNull();");
                Initialize("item");
                code.Line("output[i] = destination;");
                code.Close();
            }
            else
            {
                code.Line("var output = CollectionsMarshal.AsSpan(result);");
                if (map.Strategy == MappingStrategy.Bitwise) code.Line("MapIntoSpan(items, output);");
                else code.Line($"for (int i = 0; i < items.Length; i++) output[i] = {call};");
            }
        }
        else code.Line($"for (int i = 0; i < items.Length; i++) result.Add({call});");
        code.Line("return result;");
        code.Close();
        code.Summary($"Maps the input into a new array using {route.Owner.Name}.");
        code.Open($"{access} static {t}[] MapTo{route.Name}Array({s}[] source{suffix})");
        code.Line(SourceGuard);
        code.Line(map.Strategy == MappingStrategy.Bitwise ? $"var result = GC.AllocateUninitializedArray<{t}>(source.Length);" : $"var result = new {t}[source.Length];");
        code.Line($"MapIntoSpan((ReadOnlySpan<{s}>)source, (Span<{t}>)result{route.Arguments});");
        code.Line("return result;");
        code.Close();
        code.Summary($"Maps into the supplied destination span using {route.Owner.Name}.");
        code.Line(Code.Inline);
        code.Open($"{access} static void MapIntoSpan(ReadOnlySpan<{s}> source, Span<{t}> destination{suffix})");
        code.Line("if (destination.Length < source.Length) throw new ArgumentException(\"Destination span is shorter than source span.\", nameof(destination));");
        if (map.Strategy == MappingStrategy.Bitwise)
        {
            code.Line($"MemoryMarshal.Cast<{s}, {t}>(source).CopyTo(destination);");
            code.Close();
            return;
        }
        if (s == t)
        {
            code.Open("if (source.Overlaps(destination, out var offset) && offset > 0)");
            code.Line($"for (int i = source.Length - 1; i >= 0; i--) destination[i] = MapTo{route.Name}(source[i]{route.Arguments});");
            code.Line("return;");
            code.Close();
        }
        code.Line($"for (int i = 0; i < source.Length; i++) destination[i] = MapTo{route.Name}(source[i]{route.Arguments});");
        code.Close();
    }
}
