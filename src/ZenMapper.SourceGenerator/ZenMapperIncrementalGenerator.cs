using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace ZenMapper.SourceGenerator;

[Generator(LanguageNames.CSharp)]
public sealed class ZenMapperIncrementalGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var candidates = context.SyntaxProvider.CreateSyntaxProvider(
            static (node, _) => node is ClassDeclarationSyntax c && (c.BaseList != null || c.AttributeLists.Count != 0),
            ProfileSyntaxParser.Read).Where(static c => c != null).Select(static (c, _) => c!).WithTrackingName("Profiles");
        var audit = context.AnalyzerConfigOptionsProvider.Select(static (options, _) =>
            options.GlobalOptions.TryGetValue("build_property.ZenMapperEmitPlan", out var value) && bool.TryParse(value, out var enabled) && enabled);
        var plan = candidates.Collect().Combine(audit).Select(static (input, _) => MappingGraph.Build(input.Left, input.Right)).WithTrackingName("MappingPlan");
        var files = plan.SelectMany(static (p, _) => p.Files.AsImmutableArray()).WithTrackingName("GeneratedMaps");
        context.RegisterSourceOutput(files, static (ctx, file) => ctx.AddSource(file.Name, SourceText.From(file.Text, Encoding.UTF8)));
        var diagnostics = plan.SelectMany(static (p, _) => p.Issues.AsImmutableArray()).Combine(context.CompilationProvider);
        context.RegisterSourceOutput(diagnostics, static (ctx, item) =>
        {
            var tree = item.Right.SyntaxTrees.First(t => t.FilePath == item.Left.Site.Path);
            ctx.ReportDiagnostic(item.Left.Create(tree));
        });
    }
}

internal sealed class Route(ProfilePlan owner, TypeMapPlanModel map)
{
    public readonly ProfilePlan Owner = owner;
    public TypeMapPlanModel Map = map;
    public readonly Dictionary<Pair, Route> Dependencies = [];
    public readonly List<string> Services = [];
    public string? ProjectorAlias;
    public bool HasFailures;
    public bool HasEnumSwitch = map.Enum?.Arms != null;
    public bool NestedFailure(MemberBindingPlan binding) => binding.Nested != null && Dependencies[binding.Nested].HasFailures;
    public string Prefix => Owner.FullName + "Maps.";
    public string Name { get; set; } = map.TargetName;
    public string? PairAlias;
    public string PairName => PairAlias ?? Map.SourceName + "To" + Name;
    public string Parameters => string.Concat(Services.Select((type, i) => $", {type} service{i}"));
    public string Arguments => string.Concat(Services.Select((_, i) => $", service{i}"));
    public string Service(string type) => "service" + Services.IndexOf(type);
    public string ArgumentsFor(Route child) => string.Concat(child.Services.Select(s => ", " + Service(s)));
    public string Visibility => Owner.Public && Map.Public && Services.Count == 0 ? "public" : "internal";
}

internal sealed class MappingGraph
{
    private readonly List<Issue> issues = [];
    private readonly List<OutputFile> files = [];
    private readonly HashSet<Route> complete = [];
    private readonly HashSet<Route> active = [];

    public static Output Build(ImmutableArray<Candidate> items, bool audit) => new MappingGraph().Generate(items, audit);

    private Output Generate(ImmutableArray<Candidate> items, bool audit)
    {
        var profiles = items.Select(i => i.Profile).OfType<ProfilePlan>().ToArray();
        var configs = items.Select(i => i.Composition).OfType<CompositionPlanModel>().ToList();
        foreach (var item in items) issues.AddRange(item.Issues.AsImmutableArray());
        foreach (var p in profiles) issues.AddRange(p.Issues.AsImmutableArray());
        var routes = profiles.SelectMany(p => p.Maps.AsImmutableArray().Select(m => new Route(p, m))).ToArray();
        if (routes.Length == 0)
        {
            if (audit) files.Add(PlanMarkdownEmitter.Emit(routes));
            return new(files.ToArray(), issues.ToArray());
        }
        if (configs.Count == 0)
            configs.Add(new(profiles[0].Namespace, "AppZenMapper", profiles.All(p => p.Public), default, routes[0].Map.Site));
        var groups = configs.Select(c => (Config: c, Routes: routes.Where(r => c.Profiles.Length == 0 ||
            c.Profiles.AsImmutableArray().Contains(r.Owner.FullName)).ToArray())).ToArray();
        foreach (var (c, selected) in groups)
        {
            foreach (var name in c.Profiles)
                if (!profiles.Any(p => p.FullName == name)) issues.Add(new(2, c.Site, $"Unknown profile '{name}'."));
            foreach (var duplicate in selected.Where(r => !r.Map.Synthetic).GroupBy(r => r.Map.Pair).Where(g => g.Count() > 1))
                issues.Add(new(9, duplicate.Last().Map.Site, $"Duplicate mapping from '{duplicate.Key.Source}' to '{duplicate.Key.Target}' in '{c.Name}'."));
        }
        if (HasErrors()) return new(default, issues.ToArray());
        foreach (var route in routes)
        {
            var scope = groups.Where(g => g.Routes.Contains(route)).SelectMany(g => g.Routes).Distinct().ToArray();
            Resolve(route, scope.Length == 0 ? routes : scope);
        }
        foreach (var group in groups)
            foreach (var route in group.Routes)
                if (route.Dependencies.Values.Any(r => !group.Routes.Contains(r)))
                    issues.Add(new(3, route.Map.Site, $"Register all nested maps in '{group.Config.Name}'."));
        if (HasErrors()) return new(default, issues.ToArray());
        AssignNames(routes);
        foreach (var profile in profiles)
        {
            var owned = routes.Where(r => r.Owner == profile).ToArray();
            if (owned.Length > 0)
                files.Add(new(profile.FullName.Substring(8) + "Maps.g.cs", DirectMapEmitter.Emit(profile, owned)));
        }
        foreach (var table in routes.Where(r => r.Map.Patch).GroupBy(r => (r.Owner.Namespace, r.Map.Target)))
        {
            var route = table.First();
            files.Add(new(route.Owner.Namespace + "." + route.Name + "Members.g.cs", DirectMapEmitter.EmitMembers(route)));
        }
        foreach (var (config, selected) in groups)
        {
            if (selected.Length != 0)
                files.Add(new(config.Namespace + "." + config.Name + ".g.cs", CompositionMapperEmitter.Emit(config, selected.GroupBy(r => r.Map.Pair).Select(g => g.OrderBy(r => r.Map.Synthetic).First()).ToArray())));
        }
        if (audit) files.Add(PlanMarkdownEmitter.Emit(routes));
        return new(files.ToArray(), issues.ToArray());
    }

    private bool HasErrors() => issues.Any(i => Diagnostics.Get(i.Number).DefaultSeverity == DiagnosticSeverity.Error);

    private static void AssignNames(Route[] routes)
    {
        foreach (var scope in routes.GroupBy(r => r.Owner.Namespace))
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            void Reserve(string name)
            {
                names.Add(name);
                names.Add(name + "List");
                names.Add(name + "Array");
                if (name.EndsWith("List", StringComparison.Ordinal)) names.Add(name.Substring(0, name.Length - 4));
                if (name.EndsWith("Array", StringComparison.Ordinal)) names.Add(name.Substring(0, name.Length - 5));
            }
            foreach (var route in scope) Reserve(route.Name);
            foreach (var group in scope.GroupBy(r => r.Map.TargetName).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                var targets = group.GroupBy(r => r.Map.Target).ToArray();
                if (targets.Length == 1) continue;
                var duplicateSignature = group.GroupBy(r => (r.Owner.FullName, r.Map.Source)).Any(g => g.Count() > 1);
                if (!duplicateSignature && targets.Count(t => t.Any(r => r.Map.Patch)) < 2) continue;
                foreach (var target in targets.OrderBy(g => g.Key, StringComparer.Ordinal))
                {
                    var name = Code.UniqueName(target.Key, names);
                    Reserve(name);
                    foreach (var route in target) route.Name = name;
                }
            }
            foreach (var profile in scope.GroupBy(r => r.Owner.FullName))
            {
                var pairs = profile.GroupBy(r => r.PairName).ToArray();
                var reserved = new HashSet<string>(pairs.Select(g => g.Key), StringComparer.Ordinal);
                foreach (var group in pairs.Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
                    foreach (var route in group.OrderBy(r => r.Map.Source, StringComparer.Ordinal).ThenBy(r => r.Map.Target, StringComparer.Ordinal))
                        route.PairAlias = Code.UniqueName(route.Map.Source + "To" + route.Name, reserved);
            }
            var projectors = scope.Where(r => r.Map.Projection).GroupBy(r => r.PairName).ToArray();
            var types = new HashSet<string>(projectors.Select(g => g.Key), StringComparer.Ordinal);
            foreach (var group in projectors.Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal))
                foreach (var route in group.OrderBy(r => r.Owner.Name, StringComparer.Ordinal))
                    route.ProjectorAlias = Code.UniqueName(route.Owner.Name + route.PairName, types);
        }
    }

    private void Resolve(Route route, Route[] scope)
    {
        if (complete.Contains(route)) return;
        var m = route.Map;
        if (!active.Add(route))
        {
            issues.Add(new(6, m.Site, $"Recursive mapping of '{m.Source}' to '{m.Target}'. Ignore or share the recursive member."));
            return;
        }
        Route? Find(Pair key)
        {
            if (route.Dependencies.TryGetValue(key, out var known)) return known;
            var matches = scope.Where(r => r.Map.Pair == key).ToArray();
            if (matches.Any(r => !r.Map.Synthetic)) matches = matches.Where(r => !r.Map.Synthetic).ToArray();
            else if (matches.Length > 1) matches = matches.Take(1).ToArray();
            if (matches.Length != 1)
            {
                issues.Add(new(3, m.Site, $"Expected one mapping from '{key.Source}' to '{key.Target}'."));
                return null;
            }
            return route.Dependencies[key] = matches[0];
        }
        MemberBindingPlan ResolveRegistration(MemberBindingPlan b) =>
            b.Registered is { } option && scope.Any(r => r.Map.Pair == option.Pair && !r.Map.Synthetic && r.Map.Enum == null)
                ? b with { Kind = option.Kind, Nested = option.Pair, Enum = null, ErrorCode = null }
                : b;

        if (m.Base != null && Find(m.Base) is { } parent)
        {
            if (parent.Map.Base != null) Resolve(parent, scope);
            var inherited = parent.Map.Bindings.AsImmutableArray().Where(b => b.Explicit).ToDictionary(b => b.Name);
            var merged = m.Bindings.AsImmutableArray().Select(b =>
            {
                if (b.Explicit || !inherited.TryGetValue(b.Name, out var rule)) return b;
                rule = ResolveRegistration(rule);
                if (m.Projection && !parent.Map.Projection && rule.Kind is BindingKind.Custom or BindingKind.Enum)
                    issues.Add(new(7, m.Site, $"Enable projection on the base map to inherit '{b.Name}'."));
                if (m.TryMap && rule.Enum?.Arms != null && rule.ErrorCode == null)
                    issues.Add(new(2, m.Site, $"Enable TryMap on the base map to inherit '{b.Name}'."));
                if (!m.TryMap && rule.ErrorCode != null)
                    issues.Add(new(2, m.Site, $"Enable TryMap on the derived map to inherit '{b.Name}'."));
                return rule with { Bit = b.Bit, Argument = b.Argument, Writable = b.Writable, InitOnly = b.InitOnly, Required = b.Required };
            }).ToArray();
            route.Map = m = m with { Bindings = merged };
        }
        if (m.Bindings.AsImmutableArray().Any(b => b.Registered != null))
        {
            var bindings = m.Bindings.AsImmutableArray().Select(ResolveRegistration).ToArray();
            route.Map = m = m with { Bindings = bindings };
        }
        foreach (var b in m.Bindings)
        {
            if (b.Enum?.Arms != null) route.HasEnumSwitch = true;
            if (m.Projection && (b.Condition != null || b.Precondition != null || b.Service != null || b.ErrorCode != null ||
                b.PatchType != null || b.Enum?.Arms != null || b.Kind == BindingKind.CopyCollection || b.Argument >= 0 && b.Required))
                issues.Add(new(7, m.Site, $"'{b.Name}' cannot be projected with the same semantics."));
            if (b.Kind == BindingKind.Missing)
            {
                var canIgnore = !b.Explicit && b.Writable && !b.Required && b.Argument < 0;
                issues.Add(new(1, m.Site, canIgnore ? $"Map or ignore '{b.Name}'." : $"Explicitly map '{b.Name}'.", canIgnore ? b.Name : null));
            }
            if (b.Sensitive) issues.Add(new(11, m.Site, $"'{b.Name}' reads sensitive data. Use an explicit MapFrom or Ignore."));
            if (m.Strict && !b.Explicit) issues.Add(new(12, m.Site, $"Explicitly bind '{b.Name}' or ignore it."));
            if (b.Nested != null && Find(b.Nested) is { } child)
            {
                Resolve(child, scope);
                route.HasEnumSwitch |= child.HasEnumSwitch;
                if (child.HasFailures || m.TryMap && child.HasEnumSwitch)
                {
                    route.HasFailures = true;
                    if (m.TryMap && (b.Kind != BindingKind.Nested || !child.Map.TryMap || b.PatchType != null ||
                        b.Condition != null || b.Precondition != null || b.Fallback != null))
                        issues.Add(new(2, m.Site, $"Use an unconditional nested TryMap for '{b.Name}'."));
                    if (m.Patch && !m.TryMap)
                        issues.Add(new(8, m.Site, $"Enable TryMap to check '{b.Name}' before patching."));
                }
                if (m.Projection && (!child.Map.Projection || b.Kind != BindingKind.Nested))
                    issues.Add(new(7, m.Site, $"Nested projection requires a projectable object mapping for '{b.Name}'."));
            }
            if (b.Service != null) AddService(b.Service);
            if (b.ErrorCode != null) route.HasFailures = true;
        }
        foreach (var key in m.Includes)
        {
            if (Find(key) is not { } child) continue;
            Resolve(child, scope);
            route.HasFailures |= child.HasFailures;
            route.HasEnumSwitch |= child.HasEnumSwitch;
        }
        if (m.Converter != null) AddService(m.Converter);
        if (m.TryConverter != null)
        {
            AddService(m.TryConverter);
            route.HasFailures = true;
        }

        void AddService(string type)
        {
            if (!route.Services.Contains(type)) route.Services.Add(type);
        }
        foreach (var child in route.Dependencies.Values)
            foreach (var type in child.Services) AddService(type);
        active.Remove(route);
        complete.Add(route);
    }
}
