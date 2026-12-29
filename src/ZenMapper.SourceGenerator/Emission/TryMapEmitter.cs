using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace ZenMapper.SourceGenerator;

internal sealed partial class DirectMapEmitter
{
    private string TokenBlock => Block(route);
    private static string Block(Route r) => $"Errors{r.Map.SourceName}To{r.Map.TargetName}";

    private static IEnumerable<(int Bit, string Member, string Path, string Code, string Message)> Descriptors(Route r)
    {
        if (r.Map.TryConverter != null) yield return (0, "", "", "Map.Convert", "Conversion failed.");
        foreach (var b in r.Map.Bindings)
        {
            if (b.ErrorCode != null)
                yield return (b.Bit, b.Name, b.Name, b.ErrorCode, $"Failed to convert '{b.Name}' to {b.Underlying}.");
            else if (r.NestedFailure(b))
                foreach (var child in Descriptors(r.Dependencies[b.Nested!]))
                    yield return (b.Bit, b.Name, child.Path.Length == 0 ? b.Name : b.Name + "." + child.Path, child.Code, child.Message);
        }
    }

    private void EmitTryMap()
    {
        var descriptors = Descriptors(route).ToArray();
        if (descriptors.Length != 0)
        {
            code.Open($"internal static class {TokenBlock}");
            code.Line("internal static readonly int Start = global::ZenMapper.Internal.MapErrorDescriptorRegistry.RegisterBlock([");
            foreach (var d in descriptors)
            {
                var error = SymbolDisplay.FormatLiteral(d.Code, true);
                var message = SymbolDisplay.FormatLiteral(d.Message, true);
                code.Line($"    new({d.Bit}, \"{d.Member}\", \"{d.Path}\", {error}, {message}),");
            }
            code.Line("]);");
            code.Close();
        }
        OpenDirectMethod($"global::ZenMapper.MapResult<{map.Target}>", "TryMapTo", null);
        if (map.TryConverter != null)
        {
            code.Line($"if ({route.Service(map.TryConverter)}.TryConvert(in source, out var converted, out var message)) return new(converted);");
            code.Line($"return global::ZenMapper.Internal.MapConversion.Failure<{map.Target}>({TokenBlock}.Start, message);");
        }
        else
        {
            Preflight(map.Target);
            Construct(fallible: true);
        }
        code.Close();
    }

    private void Preflight(string? result)
    {
        var errors = members.Where(b => b.ErrorCode != null || route.NestedFailure(b)).ToArray();
        if (errors.Length == 0) return;
        var wide = errors.Length > 16 || errors.Any(route.NestedFailure);
        var target = result ?? map.Target;
        if (wide)
        {
            code.Line("var errors = new global::ZenMapper.Internal.MapErrorBuffer(stackalloc global::ZenMapper.MapErrorToken[16]);");
            foreach (var b in errors)
            {
                if (b.Kind == BindingKind.Numeric && b.SourceNullable) code.Line($"{b.Parse}? numeric{b.Bit};");
                code.Line(route.NestedFailure(b) ? $"{Type(b)} nestedValue{b.Bit} = default!;" : $"{b.Underlying}{(b.Enum != null ? "?" : "")} parsed{b.Bit};");
            }
            code.Open("try");
        }
        else code.Line("int failed = 0;");
        var offset = 0;
        foreach (var b in errors)
        {
            if (route.NestedFailure(b))
            {
                var child = route.Dependencies[b.Nested!];
                var input = b.Expression;
                if (b.SourceNullable)
                {
                    input = $"inner{b.Bit}";
                    code.Open($"if (({b.Expression}) is {{ }} {input})");
                }
                var resultName = $"nestedResult{b.Bit}";
                code.Line($"var {resultName} = {child.Prefix}TryMapTo{child.Name}({input}{route.ArgumentsFor(child)});");
                code.Line($"if ({resultName}.IsSuccess) nestedValue{b.Bit} = {resultName}.Value;");
                code.Line($"else errors.AddNested({resultName}, {TokenBlock}.Start + {offset} - {child.Prefix}{Block(child)}.Start);");
                if (b.SourceNullable) code.Close();
                offset += Descriptors(child).Count();
                continue;
            }
            var failure = wide ? $"errors.Add({TokenBlock}.Start + {offset})" : $"failed |= {1 << offset}";
            offset++;
            if (b.Enum is { Arms: { } arms })
            {
                var declaration = wide ? "" : b.Underlying + "? ";
                var present = b.SourceNullable ? $"input{b.Bit}.HasValue && " : "";
                code.Line($"var input{b.Bit} = {b.Expression};");
                code.Line($"{declaration}parsed{b.Bit} = input{b.Bit} switch {{ {arms}_ => null }};");
                code.Line($"if ({present}!parsed{b.Bit}.HasValue) {failure};");
                continue;
            }
            var method = b.Kind == BindingKind.Parse ? b.Parse :
                $"global::ZenMapper.Internal.MapConversion.TryNumber<{b.Parse}, {b.Underlying}>";
            var argument = b.Expression;
            if (b.Kind == BindingKind.Numeric && b.SourceNullable)
            {
                var declaration = wide ? "" : b.Parse + "? ";
                code.Line($"{declaration}numeric{b.Bit} = {argument};");
                argument = $"numeric{b.Bit}.GetValueOrDefault()";
            }
            var variable = (wide ? "" : "var ") + "parsed" + b.Bit;
            code.Line($"if (!{method}({argument}, out {variable})) {failure};");
        }
        var invalid = wide ? "errors.HasErrors" : "failed != 0";
        var failureResult = wide ? $"errors.ToFailureResult<{target}>()" :
            $"global::ZenMapper.Internal.MapConversion.Failures<{target}>({TokenBlock}.Start, failed)";
        var action = result == null ? $"throw new global::ZenMapper.MappingException({failureResult}.GetError(0))" : $"return {failureResult}";
        code.Line($"if ({invalid}) {action};");
        if (wide)
        {
            code.Close();
            code.Open("finally");
            code.Line("errors.ReleasePool();");
            code.Close();
        }
    }
}
