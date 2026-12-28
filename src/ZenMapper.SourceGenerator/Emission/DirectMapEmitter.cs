using System;
using System.Collections.Generic;
using System.Linq;

namespace ZenMapper.SourceGenerator;

internal sealed partial class DirectMapEmitter(Code code, Route route)
{
    private readonly TypeMapPlanModel map = route.Map;
    private readonly MemberBindingPlan[] members = route.Map.Bindings.AsImmutableArray().Where(b => b.Kind != BindingKind.Ignored).ToArray();

    public static string Emit(ProfilePlan profile, Route[] routes)
    {
        var code = new Code(profile.Namespace, profile.Imports);
        var visibility = profile.Public ? "public" : "internal";
        code.Open($"{visibility} static partial class {profile.Name}Maps");
        foreach (var route in routes)
        {
            var emitter = new DirectMapEmitter(code, route);
            emitter.EmitMap();
            emitter.EmitCollections();
        }
        code.Close();
        return code.ToString();
    }

    private void EmitMap()
    {
        var args = $"in {map.Source} source";
        code.Line(Code.Inline);
        code.Open($"{route.Visibility} static {map.Target} MapTo{route.Name}({args}{route.Parameters})");
        CheckSource();
        foreach (var key in map.Includes.AsImmutableArray().Select((pair, i) => (Pair: pair, Index: i)))
        {
            var child = route.Dependencies[key.Pair];
            code.Line($"if (source is {key.Pair.Source} derived{key.Index}) return {child.Prefix}MapTo{child.Name}(derived{key.Index}{route.ArgumentsFor(child)});");
        }
        if (map.Converter != null)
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
            code.Line(Code.Inline);
            code.Open($"{route.Visibility} static void MapInto{route.Name}({args}, {map.Target} destination{route.Parameters})");
            CheckSource();
            code.Line("ArgumentNullException.ThrowIfNull(destination);");
            if (map.Before != null) code.Line(map.Before + ";");
            foreach (var b in members) Assign(b);
            if (map.After != null) code.Line(map.After + ";");
            code.Close();
        }
    }

    private void CheckSource()
    {
        if (!map.ValueSource) code.Line("ArgumentNullException.ThrowIfNull(source);");
    }

    private void Construct()
    {
        var ctor = map.Construct ?? $"new {map.Target}({string.Join(", ", members.Where(b => b.Argument >= 0).OrderBy(b => b.Argument).Select(b => Value(b)))})";
        var remaining = members.Where(b => b.Argument < 0 || b.Required).ToArray();
        var initial = remaining.Where(b => map.Construct == null && (b.InitOnly || b.Required ||
            map.Before == null && b.Service == null && b.Condition == null && b.Precondition == null && b.PatchType == null)).ToArray();
        var setters = remaining.Except(initial).ToArray();
        if (initial.Length != 0)
            ctor += " { " + string.Join(", ", initial.Select(b => b.Name.Id() + " = " + Value(b))) + " }";
        if (setters.Length == 0 && map.Before == null && map.After == null)
        {
            code.Line("return " + ctor + ";");
            return;
        }
        code.Line($"{map.Target} destination = {ctor};");
        if (map.Before != null) code.Line(map.Before + ";");
        foreach (var b in setters) Assign(b);
        if (map.After != null) code.Line(map.After + ";");
        code.Line("return destination;");
    }

    private void Assign(MemberBindingPlan b)
    {
        if (b.Precondition != null) code.Open($"if ({b.Precondition})");
        if (b.PatchType != null)
        {
            code.Line($"var field{b.Bit} = {b.Expression};");
            code.Open($"if (field{b.Bit}.IsSpecified)");
        }
        var value = Value(b, b.PatchType == null ? null : $"field{b.Bit}");
        if (b.Condition != null)
        {
            code.Open("");
            code.Line($"{Type(b)} candidate = {value};");
            code.Line($"if ({b.Condition}) destination.{b.Name.Id()} = candidate;");
            code.Close();
        }
        else code.Line($"destination.{b.Name.Id()} = {value};");
        if (b.PatchType != null) code.Close();
        if (b.Precondition != null) code.Close();
    }

    private static string Type(MemberBindingPlan b) => b.Type + (b.Nullable && !b.ValueType ? "?" : "");

    private string Value(MemberBindingPlan b, string? field = null)
    {
        var expr = b.Expression;
        if (b.Service != null) expr = route.Service(b.Service) + ".Resolve(in source, destination)";
        if (b.PatchType != null)
        {
            var patch = field ?? $"({expr})";
            expr = b.Nullable && b.ValueType && field != null
                ? $"({patch}.IsNull ? default({b.Type}) : {patch}.Value)"
                : patch + ".GetValueOrDefault()";
        }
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
                _ => $"{method}({source}{arguments})"
            };
            expr = b.SourceNullable ? $"(({expr}) is {{ }} {source} ? {mapped} : default)" : mapped;
        }
        if (b.Fallback != null && (b.SourceNullable || b.PatchType != null || !b.ValueType)) expr = $"(({expr}) ?? {b.Fallback})";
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
        var call = $"MapTo{route.Name}(in items[i]{route.Arguments})";
        code.Open($"{access} static List<{t}> MapTo{route.Name}List(List<{s}> source{suffix})");
        code.Line("ArgumentNullException.ThrowIfNull(source);");
        code.Line($"var result = new List<{t}>(source.Count);");
        code.Line($"ReadOnlySpan<{s}> items = CollectionsMarshal.AsSpan(source);");
        if (map.ValueSource && map.ValueTarget && map.Convert == null && map.Construct == null && !map.TryMap &&
            route.Services.Count == 0 && map.Before == null && map.After == null && members.All(b => b.Kind == BindingKind.Direct))
        {
            code.Line("CollectionsMarshal.SetCount(result, items.Length);");
            code.Line("var output = CollectionsMarshal.AsSpan(result);");
            code.Line($"for (int i = 0; i < items.Length; i++) output[i] = {call};");
        }
        else code.Line($"for (int i = 0; i < items.Length; i++) result.Add({call});");
        code.Line("return result;");
        code.Close();
        code.Open($"{access} static {t}[] MapTo{route.Name}Array({s}[] source{suffix})");
        code.Line("ArgumentNullException.ThrowIfNull(source);");
        code.Line($"var result = new {t}[source.Length];");
        code.Line($"MapIntoSpan(source, result{route.Arguments});");
        code.Line("return result;");
        code.Close();
        code.Line(Code.Inline);
        code.Open($"{access} static void MapIntoSpan(ReadOnlySpan<{s}> source, Span<{t}> destination{suffix})");
        code.Line("if (destination.Length < source.Length) throw new ArgumentException(\"Destination span is shorter than source span.\", nameof(destination));");
        if (s == t)
        {
            code.Open("if (source.Overlaps(destination, out var offset) && offset > 0)");
            code.Line($"for (int i = source.Length - 1; i >= 0; i--) destination[i] = MapTo{route.Name}(in source[i]{route.Arguments});");
            code.Line("return;");
            code.Close();
        }
        code.Line($"for (int i = 0; i < source.Length; i++) destination[i] = MapTo{route.Name}(in source[i]{route.Arguments});");
        code.Close();
    }
}
