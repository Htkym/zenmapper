using System.Collections.Generic;
using System.Linq;

namespace ZenMapper.SourceGenerator;

internal static partial class CompositionMapperEmitter
{
    public static string Emit(CompositionPlanModel config, Route[] routes)
    {
        var code = new Code(config.Namespace);
        var name = config.Name;
        var visibility = config.Public ? "public" : "internal";
        var services = routes.SelectMany(r => r.Services).Distinct().ToList();
        var interfaces = new List<string> { "global::ZenMapper.IMapper" };
        foreach (var route in routes)
        {
            var m = route.Map;
            var pair = $"<{m.Source}, {m.Target}>";
            interfaces.Add("global::ZenMapper.ITypedMapper" + pair);
            interfaces.Add("global::ZenMapper.ITypedBufferMapper" + pair);
            interfaces.Add($"global::ZenMapper.ITypedMapper<List<{m.Source}>, List<{m.Target}>>");
            interfaces.Add($"global::ZenMapper.ITypedMapper<{m.Source}[], {m.Target}[]>");
            if (m.CanUpdate) interfaces.Add("global::ZenMapper.ITypedUpdater" + pair);
        }
        var ctor = services.Count == 0 ? "" : "(" + string.Join(", ", services.Select((type, i) => $"{type} service{i}")) + ")";
        code.Open($"{visibility} sealed partial class {name}{ctor} : {string.Join(",\n    ", interfaces)}");
        if (services.Count == 0) code.Line($"public static readonly {name} Default = new();");
        foreach (var r in routes)
        {
            var s = r.Map.Source;
            var t = r.Map.Target;
            var args = string.Concat(r.Services.Select(svc => ", service" + services.IndexOf(svc)));
            var method = r.Prefix + "MapTo" + r.Name;
            code.Line(Code.Inline);
            code.Line($"{t} global::ZenMapper.ITypedMapper<{s}, {t}>.Map(in {s} source) => {method}(in source{args});");
            code.Line($"List<{t}> global::ZenMapper.ITypedMapper<List<{s}>, List<{t}>>.Map(in List<{s}> source) => {method}List(source{args});");
            code.Line($"{t}[] global::ZenMapper.ITypedMapper<{s}[], {t}[]>.Map(in {s}[] source) => {method}Array(source{args});");
            code.Line($"void global::ZenMapper.ITypedBufferMapper<{s}, {t}>.MapInto(ReadOnlySpan<{s}> source, Span<{t}> destination) => {r.Prefix}MapIntoSpan(source, destination{args});");
            if (r.Map.CanUpdate)
                code.Line($"void global::ZenMapper.ITypedUpdater<{s}, {t}>.MapInto(in {s} source, {t} destination) => {r.Prefix}MapInto{r.Name}(in source, destination{args});");
        }
        code.Line(Code.Inline);
        code.Line("public D Map<S, D>(in S source) => this is global::ZenMapper.ITypedMapper<S, D> typed ? typed.Map(in source) : throw Missing<S, D>();");
        code.Open("public D Map<D>(object source)");
        code.Line("ArgumentNullException.ThrowIfNull(source);");
        for (var i = 0; i < routes.Length; i++)
        {
            var m = routes[i].Map;
            code.Open($"if (typeof(D) == typeof({m.Target}) && source is {m.Source} value{i})");
            code.Line($"var mapped = Map<{m.Source}, {m.Target}>(in value{i});");
            code.Line($"return global::System.Runtime.CompilerServices.Unsafe.As<{m.Target}, D>(ref mapped);");
            code.Close();
        }
        code.Line("throw new InvalidOperationException($\"No mapping from {source.GetType()} to {typeof(D)}.\");");
        code.Close();
        code.Line(Code.Inline);
        code.Open("public void MapInto<S, D>(in S source, D destination)");
        code.Line("if (this is global::ZenMapper.ITypedUpdater<S, D> typed) typed.MapInto(in source, destination); else throw Missing<S, D>();");
        code.Close();
        code.Open("public void MapInto<S, D>(ReadOnlySpan<S> source, Span<D> destination)");
        code.Line("if (this is global::ZenMapper.ITypedBufferMapper<S, D> typed) typed.MapInto(source, destination); else throw Missing<S, D>();");
        code.Close();
        code.Line("public global::ZenMapper.PatchResult<D> Patch<S, D>(in S source, D destination) => this is global::ZenMapper.ITypedPatcher<S, D> patcher ? patcher.Patch(in source, destination) : throw Missing<S, D>();");
        code.Line("public global::ZenMapper.MapResult<D> TryMap<S, D>(in S source) => this is global::ZenMapper.ITypedFallibleMapper<S, D> mapper ? mapper.TryMap(in source) : throw Missing<S, D>();");
        code.Open("public IQueryable<D> ProjectTo<S, D>(IQueryable<S> query)");
        code.Line("ArgumentNullException.ThrowIfNull(query);");
        code.Line("throw Missing<S, D>();");
        code.Close();
        code.Line("private static Exception Missing<S, D>() => new InvalidOperationException($\"No registered mapping for this operation from {typeof(S)} to {typeof(D)}.\");");
        code.Close();

        var extension = name == "AppZenMapper" ? "AddZenMapper" : "Add" + name;
        code.Open($"{visibility} static class {name}ServiceCollectionExtensions");
        code.Open($"public static IServiceCollection {extension}(this IServiceCollection services)");
        code.Line("ArgumentNullException.ThrowIfNull(services);");
        var factory = name + ".Default";
        if (services.Count != 0)
        {
            var resolve = string.Join(", ", services.Select(type => $"provider.GetRequiredService<{type}>()"));
            factory = $"static provider => new {name}({resolve})";
        }
        code.Line($"return global::ZenMapper.ZenMapperServiceCollectionExtensions.AddZenMapper<{name}>(services, {factory});");
        code.Close();
        code.Close();
        return code.ToString();
    }
}
