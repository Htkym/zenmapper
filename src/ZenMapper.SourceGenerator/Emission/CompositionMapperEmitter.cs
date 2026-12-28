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
            if (m.Patch)
            {
                interfaces.Add("global::ZenMapper.ITypedPatcher" + pair);
                interfaces.Add("global::ZenMapper.IGuardedPatcher" + pair);
            }
            if (m.Projection) interfaces.Add("global::ZenMapper.ITypedProjector" + pair);
            if (m.TryMap) interfaces.Add("global::ZenMapper.ITypedFallibleMapper" + pair);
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
            void EmitCreate(string from, string to, string call, bool valueDestination = false)
            {
                var contract = $"global::ZenMapper.ITypedMapper<{from}, {to}>";
                code.Line(Code.Inline);
                code.Line($"{to} {contract}.Map(in {from} source) => {call};");
                if (valueDestination) return;
                code.Line(Code.Inline);
                code.Line($"{to} {contract}.MapExact(in {from} source, global::System.Type destinationType) => destinationType == typeof({to}) ? {call} : throw Missing<{from}>(destinationType);");
            }
            EmitCreate(s, t, $"{method}(source{args})", r.Map.ValueTarget);
            EmitCreate($"List<{s}>", $"List<{t}>", $"{method}List(source{args})");
            EmitCreate($"{s}[]", $"{t}[]", $"{method}Array(source{args})");
            code.Line($"void global::ZenMapper.ITypedBufferMapper<{s}, {t}>.MapInto(ReadOnlySpan<{s}> source, Span<{t}> destination) => {r.Prefix}MapIntoSpan(source, destination{args});");
            if (r.Map.Projection)
                code.Line($"static global::System.Linq.Expressions.Expression<Func<{s}, {t}>> global::ZenMapper.ITypedProjector<{s}, {t}>.Projection => {r.Prefix}{r.Map.SourceName}To{r.Name}Projection;");
            if (r.Map.TryMap)
                code.Line($"global::ZenMapper.MapResult<{t}> global::ZenMapper.ITypedFallibleMapper<{s}, {t}>.TryMap(in {s} source) => {r.Prefix}TryMapTo{r.Name}(in source{args});");
            if (r.Map.Patch)
            {
                var guarded = $"global::ZenMapper.IGuardedPatcher<{s}, {t}>";
                var table = r.Owner.FullName.Substring(0, r.Owner.FullName.Length - r.Owner.Name.Length) + r.Name + "Members";
                code.Line($"global::ZenMapper.PatchResult<{t}> global::ZenMapper.ITypedPatcher<{s}, {t}>.Patch(in {s} source, {t} destination) => {r.Prefix}Patch{r.Name}(in source, destination{args});");
                code.Line($"global::ZenMapper.PatchResult<{t}> {guarded}.Patch<TGuard>(in {s} source, {t} destination, ref TGuard guard) => {r.Prefix}Patch{r.Name}(in source, destination, ref guard{args});");
                code.Line($"bool {guarded}.TryGetMemberName(ushort memberId, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? memberName) => {table}.TryGetMemberName(memberId, out memberName);");
            }
            if (r.Map.CanUpdate)
            {
                var update = $"global::ZenMapper.ITypedUpdater<{s}, {t}>";
                var call = $"{r.Prefix}MapInto{r.Name}(source, destination{args});";
                code.Line($"void {update}.MapInto(in {s} source, {t} destination) => {call}");
                code.Line(Code.Inline);
                code.Open($"void {update}.MapIntoExact(in {s} source, {t} destination, global::System.Type destinationType)");
                code.Line($"if (destinationType != typeof({t})) throw Missing<{s}>(destinationType);");
                code.Line(call);
                code.Close();
            }
        }
        code.Line(Code.Inline);
        code.Line("public D Map<S, D>(in S source) => ((global::ZenMapper.IMapper)this).Map<S, D>(in source);");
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
        code.Line("public void MapInto<S, D>(in S source, D destination) => ((global::ZenMapper.IMapper)this).MapInto<S, D>(in source, destination);");
        code.Line("public void MapInto<S, D>(ReadOnlySpan<S> source, Span<D> destination) => ((global::ZenMapper.IMapper)this).MapInto<S, D>(source, destination);");
        code.Line("public global::ZenMapper.PatchResult<D> Patch<S, D>(in S source, D destination) => ((global::ZenMapper.IMapper)this).Patch<S, D>(in source, destination);");
        code.Line("public global::ZenMapper.MapResult<D> TryMap<S, D>(in S source) => ((global::ZenMapper.IMapper)this).TryMap<S, D>(in source);");
        code.Open("public IQueryable<D> ProjectTo<S, D>(IQueryable<S> query)");
        code.Line("ArgumentNullException.ThrowIfNull(query);");
        foreach (var r in routes.Where(r => r.Map.Projection))
        {
            var m = r.Map;
            code.Line($"if (typeof(S) == typeof({m.Source}) && typeof(D) == typeof({m.Target})) return (IQueryable<D>)(object)((IQueryable<{m.Source}>)(object)query).Select({r.Prefix}{m.SourceName}To{r.Name}Projection);");
        }
        code.Line("throw Missing<S>(typeof(D));");
        code.Close();
        code.Line("private static Exception Missing<S>(global::System.Type destinationType) => new InvalidOperationException($\"No registered mapping for this operation from {typeof(S)} to {destinationType}.\");");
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
