using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.SourceGenerator;

internal sealed partial class ProfileSyntaxParser
{
    private TypeMapPlanModel Bind(Definition d, Site site, TypeMapPlanModel? forward)
    {
        var props = d.Target.Canonical();
        var bindings = new List<MemberBindingPlan>();
        var converted = d.Convert != null || d.Converter != null || d.TryConverter != null;
        var abstractTarget = d.Target.IsAbstract && d.Construct == null;
        if (d.Projection && (d.Before != null || d.After != null || d.Converter != null || d.Try || d.Includes.Count != 0 ||
            d.Members.Values.Any(r => r.Resolver != null || r.Parse) || d.Convert?.StartsWith("{", StringComparison.Ordinal) == true))
            issues.Add(new(7, site, "Projection requires pure expressions. Remove hooks, services and fallible rules."));
        if (converted && (d.Members.Count > 0 || d.Parameters.Count > 0 || d.Construct != null || d.Before != null || d.After != null ||
            new[] { d.Convert, d.Converter, d.TryConverter }.Count(s => s != null) > 1))
            throw new Unsupported("A whole-object converter cannot be combined with member rules or hooks.");
        if (d.Patch && (converted || d.Before != null || d.After != null || d.Includes.Count > 0))
            issues.Add(new(8, site, "Patch requires individual, reversible member assignments."));
        if (d.Try && (d.Before != null || d.After != null || d.Members.Values.Any(r => r.Resolver != null)))
            throw new Unsupported("TryMap evaluates all fallible conversions before constructing the destination. Remove hooks and resolvers.");
        if (abstractTarget && d.Includes.Count == 0 && !converted && d.Base == null)
            issues.Add(new(3, site, $"Register derived maps for abstract destination '{d.Target.Name}'."));
        if (!converted)
        {
            var ctor = d.Construct != null || abstractTarget ? null : d.Target.InstanceConstructors
                .Where(c => c.DeclaredAccessibility == Accessibility.Public &&
                    c.Parameters.All(p => CanSupply(d, p, props)) &&
                    d.Parameters.Keys.All(n => c.Parameters.Any(p => Same(p.Name, n))))
                .OrderByDescending(c => c.Parameters.Length).FirstOrDefault();
            if (ctor == null && d.Construct == null && !abstractTarget)
                issues.Add(new(d.Reverse ? 5 : 3, site, $"No matching public constructor for '{d.Target.Name}'. Use ForCtorParam or ConstructUsing."));
            var parameters = ctor?.Parameters.ToArray() ?? [];
            for (var bit = 0; bit < props.Length; bit++)
            {
                var p = props[bit];
                int arg = Array.FindIndex(parameters, x => Same(x.Name, p.Name));
                var writable = p.SetMethod?.DeclaredAccessibility == Accessibility.Public;
                if (arg < 0 && !writable && !d.Members.ContainsKey(p.Name)) continue;
                var rule = d.Members.TryGetValue(p.Name, out var member) ? member : null;
                if (arg >= 0 && d.Parameters.TryGetValue(parameters[arg].Name, out var param))
                {
                    if (rule != null) throw new Unsupported($"Use one rule for '{p.Name}' and its constructor argument.");
                    rule = param;
                }
                var binding = Resolve(d, site, p.Name, p.Type, bit, arg, rule, forward) with
                {
                    Writable = writable,
                    InitOnly = p.SetMethod?.IsInitOnly == true,
                    Required = p.IsRequired && !(ctor?.GetAttributes().Any(a => a.AttributeClass?.Name == "SetsRequiredMembersAttribute") ?? false)
                };
                if (binding.Kind == BindingKind.Ignored && (arg >= 0 || binding.Required))
                    issues.Add(new(1, site, $"Cannot ignore required member '{p.Name}'."));
                if (!writable && arg < 0 && binding.Kind != BindingKind.Ignored)
                    issues.Add(new(8, site, $"'{p.Name}' has no public setter or matching constructor parameter."));
                if (binding.Kind == BindingKind.Resolver && (arg >= 0 || binding.InitOnly || binding.Required))
                    throw new Unsupported("Resolvers require an existing destination instance.");
                bindings.Add(binding);
            }
            for (var i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                if (!props.Any(x => Same(x.Name, p.Name)))
                    bindings.Add(Resolve(d, site, p.Name, p.Type, props.Length + i, i,
                        d.Parameters.TryGetValue(p.Name, out var r) ? r : null, forward));
            }
            if (d.Members.Keys.Any(k => !props.Any(p => p.Name == k)))
                throw new Unsupported("ForMember must select a public instance property.");
        }
        var active = bindings.Where(b => b.Kind != BindingKind.Ignored).ToArray();
        var update = !d.Target.IsValueType && !converted && active.Length != 0 && active.All(b => b.Writable && !b.InitOnly);
        if (d.Patch && !update) issues.Add(new(8, site, "Patch requires a reference destination with mutable properties."));
        if (d.Patch && !active.Any(b => b.PatchType != null)) issues.Add(new(10, site, "Patch cannot distinguish omitted fields. Use PatchValue<T>."));
        if (d.Patch && props.Any(p => p.GetMethod?.DeclaredAccessibility != Accessibility.Public && active.Any(b => b.Name == p.Name)))
            issues.Add(new(8, site, "Patch requires public getters to compare and restore values."));
        return new(site, new(d.Source.Full(), d.Target.Full()), d.Source.Name, d.Target.Name, d.Source.IsValueType, d.Target.IsValueType,
            d.Source.Visible() && d.Target.Visible(), abstractTarget, update, d.Patch, d.Try, d.Projection, d.Clone, d.Strict,
            d.Construct, d.Convert, d.Converter, d.TryConverter, d.Before, d.After, d.Base, d.Includes.ToArray(),
            props.Select(p => p.Name).ToArray(), bindings.ToArray());
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private bool CanSupply(Definition d, IParameterSymbol p, IPropertySymbol[] props)
    {
        var prop = props.FirstOrDefault(x => Same(x.Name, p.Name));
        if (d.Parameters.ContainsKey(p.Name)) return true;
        if (prop != null && d.Members.TryGetValue(prop.Name, out var r) && !r.Ignore && r.From != null)
            return model.Compilation.ClassifyConversion(prop.Type, p.Type).IsImplicit;
        var path = d.Source.Path(p.Name);
        return path != null && (model.Compilation.ClassifyConversion(path.Last().MemberType(), p.Type).IsImplicit ||
            prop != null && SymbolEqualityComparer.Default.Equals(prop.Type, p.Type) &&
            (d.Try || path.Last().MemberType().IsPatch() || p.Type.SpecialType == SpecialType.None));
    }

    private MemberBindingPlan Resolve(Definition d, Site site, string name, ITypeSymbol target, int bit, int arg,
        Rule? rule, TypeMapPlanModel? forward)
    {
        var underlying = target.Unwrap();
        var b = new MemberBindingPlan(bit, name, target.Full(), underlying.Full(), target.Optional(), underlying.IsValueType,
            false, false, false, arg, rule != null, BindingKind.Direct, "", "",
            rule?.Precondition, rule?.Condition, rule?.Substitute);
        if (rule?.Ignore == true) return b with { Kind = BindingKind.Ignored };
        if (rule?.Resolver != null) return b with { Kind = BindingKind.Resolver, Service = rule.Resolver };
        if (rule?.From == null && forward != null && Reverse(forward, b, underlying) is { } inverse) return inverse;
        ITypeSymbol source;
        var maybeNull = false;
        if (rule?.From is { } lambda)
        {
            var expr = (ExpressionSyntax)lambda.Body;
            var info = model.GetTypeInfo(expr);
            source = info.Type ?? info.ConvertedType ?? throw new Unsupported("Cannot infer source member type.");
            var memory = LambdaParameterRewriter.Rewrite(model, lambda);
            if (d.Projection && expr.DescendantNodesAndSelf().Any(n => n is SwitchExpressionSyntax or AssignmentExpressionSyntax
                or IsPatternExpressionSyntax or ThrowExpressionSyntax or ElementBindingExpressionSyntax ||
                n is InvocationExpressionSyntax call && Method(call).ContainingType.SpecialType is not
                    (SpecialType.System_String or SpecialType.System_Decimal) && Method(call).ContainingType.Full() != "global::System.Math"))
                throw new Unsupported($"'{name}' contains a non-projectable expression.");
            b = b with
            {
                Kind = BindingKind.Custom,
                Expression = memory,
                Projection = d.Projection ? LambdaParameterRewriter.Rewrite(model, lambda, true) : memory
            };
        }
        else
        {
            var path = d.Source.Path(name);
            if (path == null)
            {
                if (d.Reverse) issues.Add(new(5, site, $"Define the reverse binding for '{name}' explicitly."));
                return b with { Kind = BindingKind.Missing };
            }
            if (path.Any(Symbols.Sensitive)) b = b with { Sensitive = true };
            var memory = "source";
            var projected = "source";
            var checks = new List<string>();
            source = d.Source;
            foreach (var part in path)
            {
                if (memory != "source" && (source.IsReferenceType || source.Optional()))
                {
                    checks.Add(projected + " != null");
                    if (source.IsValueType) projected += ".Value";
                    memory += "?";
                    maybeNull = true;
                }
                memory += "." + part.Name.Id();
                projected += "." + part.Name.Id();
                source = part.MemberType();
            }
            if (checks.Count > 0)
            {
                var lift = source.IsValueType && !source.Optional() ? "?" : "";
                projected = $"({string.Join(" && ", checks)} ? {projected} : default({source.Full()}{lift}))";
            }
            b = b with { Expression = memory, Projection = projected, Kind = path.Length > 1 ? BindingKind.Flattened : BindingKind.Direct };
        }
        if (source.IsPatch())
        {
            source = ((INamedTypeSymbol)source).TypeArguments[0];
            b = b with { PatchType = source.Full() };
            if (d.Projection) issues.Add(new(7, site, "A three-state patch cannot be translated to SQL."));
        }
        maybeNull |= source.Optional();
        b = b with { SourceNullable = maybeNull };
        if (rule?.Parse == true || d.Try && source.SpecialType == SpecialType.System_String && underlying.SpecialType != SpecialType.System_String)
        {
            if (!d.Try) throw new Unsupported("TryParseFrom requires EnableTryMap().");
            return b with { Kind = BindingKind.Parse, Parse = ParseMethod(underlying), ErrorCode = rule?.Error ?? "Map.Parse" + underlying.Name };
        }
        if (maybeNull && !target.Optional() && rule?.Substitute == null)
            issues.Add(new(4, site, $"'{name}' may be null. Supply a NullSubstitute."));
        var conversion = model.Compilation.ClassifyConversion(source.Unwrap(), underlying);
        if (conversion.IsImplicit && (!d.Clone || underlying.IsValueType || underlying.SpecialType == SpecialType.System_String))
            return b;
        if (d.Try && conversion.IsNumeric)
            return b with { Kind = BindingKind.Numeric, ErrorCode = "Map.Overflow" + underlying.Name, Parse = source.Unwrap().Full() };
        var from = source.Unwrap();
        if (d.Clone && SymbolEqualityComparer.Default.Equals(from, underlying))
        {
            var element = from switch
            {
                IArrayTypeSymbol a => a.ElementType,
                INamedTypeSymbol n when n.IsGenericType && n.Space() == "System.Collections.Generic" => n.TypeArguments.Last(),
                _ => from
            };
            if (element is INamedTypeSymbol inner && inner.IsReferenceType && inner.SpecialType != SpecialType.System_String)
                clones.Enqueue((inner, site));
            else if (from is IArrayTypeSymbol || from is INamedTypeSymbol { IsGenericType: true })
                return b with
                {
                    Kind = BindingKind.CopyCollection,
                    Parse = from is IArrayTypeSymbol ? "ToArray" :
                    from.Name == "Dictionary" ? "ToDictionary" : "ToList"
                };
        }
        if (from is IArrayTypeSymbol sa && underlying is IArrayTypeSymbol da && sa.Rank == 1 && da.Rank == 1)
            return b with { Kind = BindingKind.Array, Nested = new(sa.ElementType.Full(), da.ElementType.Full()) };
        if (from is INamedTypeSymbol fs && underlying is INamedTypeSymbol ft && fs.IsGenericType && ft.IsGenericType)
        {
            if (fs.OriginalDefinition.Full() == "global::System.Collections.Generic.Dictionary<TKey, TValue>" &&
                ft.OriginalDefinition.Full() == fs.OriginalDefinition.Full() && fs.TypeArguments[0].Full() == ft.TypeArguments[0].Full())
                return b with { Kind = BindingKind.Dictionary, Nested = new(fs.TypeArguments[1].Full(), ft.TypeArguments[1].Full()) };
            if (ft.OriginalDefinition.Full() is "global::System.Collections.Generic.List<T>" or
                "global::System.Collections.Generic.IReadOnlyList<T>" or "global::System.Collections.Generic.IList<T>" &&
                fs.TypeArguments.Length == 1 && fs.AllInterfaces.Append(fs).Any(x => x.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T))
                return b with
                {
                    Kind = fs.OriginalDefinition.Full() == "global::System.Collections.Generic.List<T>" ? BindingKind.List : BindingKind.Enumerable,
                    Nested = new(fs.TypeArguments[0].Full(), ft.TypeArguments[0].Full())
                };
        }
        return b with { Kind = BindingKind.Nested, Nested = new(from.Full(), underlying.Full()) };
    }

    private static MemberBindingPlan? Reverse(TypeMapPlanModel forward, MemberBindingPlan binding, ITypeSymbol underlying)
    {
        var paths = forward.Bindings.AsImmutableArray().Where(b => b.Kind != BindingKind.Ignored && b.Condition == null && b.Precondition == null &&
            b.Fallback == null && b.PatchType == null).Select(b => (b.Name, Path: b.Expression.Replace("?.", ".").Split('.')))
            .Where(x => x.Path.Length >= 2 && x.Path[0] == "source" && x.Path[1] == binding.Name.Id()).ToArray();
        string expr;
        if (paths.Length == 1 && paths[0].Path.Length == 2) expr = "source." + paths[0].Name.Id();
        else if (paths.Length > 0 && paths.All(x => x.Path.Length == 3 &&
            underlying.Canonical().Any(p => p.Name.Id() == x.Path[2] && p.SetMethod?.DeclaredAccessibility == Accessibility.Public)))
        {
            var fields = paths.Select(x => x.Path[2] + " = source." + x.Name.Id());
            expr = $"new {underlying.Full()} {{ {string.Join(", ", fields)} }}";
        }
        else return null;
        return binding with { Kind = BindingKind.Custom, Explicit = true, Expression = expr, Projection = expr };
    }

    private static string ParseMethod(ITypeSymbol type)
    {
        if (type.TypeKind == TypeKind.Enum) return $"global::System.Enum.TryParse<{type.Full()}>";
        var create = type.GetMembers("TryCreate").OfType<IMethodSymbol>().FirstOrDefault(m => m.IsStatic &&
            m.DeclaredAccessibility == Accessibility.Public && m.ReturnType.SpecialType == SpecialType.System_Boolean &&
            m.Parameters.Length == 2 && m.Parameters[0].Type.SpecialType == SpecialType.System_String &&
            m.Parameters[1].RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(m.Parameters[1].Type, type));
        if (create != null) return type.Full() + ".TryCreate";
        if (type.AllInterfaces.Any(t => t.OriginalDefinition.Full() == "global::System.IParsable<TSelf>"))
            return "global::ZenMapper.Internal.MapConversion.TryParse<" + type.Full() + ">";
        throw new Unsupported($"'{type.Name}' must implement IParsable or expose TryCreate(string, out T).");
    }
}
