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
        EnumConversion? enumMap = null;
        if (!converted && d.Source.TypeKind == TypeKind.Enum && d.Target.TypeKind == TypeKind.Enum)
        {
            enumMap = MatchEnum(d.Source, d.Target);
            if (enumMap == null) issues.Add(new(3, site, $"Cannot match enum members of '{d.Source.Name}' to '{d.Target.Name}'. Use ConvertUsing."));
            if (d.Projection && enumMap?.Arms != null) issues.Add(new(7, site, "An enum switch cannot be projected."));
            d.Convert = enumMap?.Apply("source");
            converted = true;
        }
        var abstractTarget = d.Target.IsAbstract && d.Construct == null;
        if (d.Projection && (d.Before != null || d.After != null || d.Converter != null || d.TryConverter != null || d.Includes.Count != 0 ||
            d.Members.Values.Any(r => r.Resolver != null || r.Parse || r.Condition != null || r.Precondition != null) || d.Convert?.StartsWith("{", StringComparison.Ordinal) == true))
            issues.Add(new(7, site, "Projection requires pure expressions. Remove hooks, services and fallible rules."));
        if (d.Projection && d.Construct != null)
            issues.Add(new(7, site, "Use a mapped constructor or a single conversion expression in projections."));
        if (converted && (d.Members.Count > 0 || d.Parameters.Count > 0 || d.Construct != null || d.Before != null || d.After != null ||
            new[] { d.Convert, d.Converter, d.TryConverter }.Count(s => s != null) > 1))
            throw new Unsupported("A whole-object converter cannot be combined with member rules or hooks.");
        if (d.Try && (d.Includes.Count > 0 || d.Convert != null || d.Converter != null))
            throw new Unsupported("Use TryConvertUsing for fallible whole-object conversions.");
        if (d.Patch && (converted || d.Before != null || d.After != null || d.Includes.Count > 0))
            issues.Add(new(8, site, "Patch requires individual, reversible member assignments."));
        if (d.Try && (d.Before != null || d.After != null || d.Members.Values.Any(r => r.Resolver != null)))
            throw new Unsupported("TryMap evaluates all fallible conversions before constructing the destination. Remove hooks and resolvers.");
        if (abstractTarget && d.Includes.Count == 0 && !converted && d.Base == null)
            issues.Add(new(3, site, $"Register derived maps for abstract destination '{d.Target.Name}'."));
        var strategy = MappingStrategy.Standard;
        if (!converted)
        {
            var ctor = d.Construct != null || abstractTarget ? null : d.Target.InstanceConstructors
                .Where(c => c.DeclaredAccessibility == Accessibility.Public &&
                    c.Parameters.All(p => CanSupply(d, p, props, forward)) &&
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
                if ((arg >= 0 || binding.InitOnly || binding.Required) &&
                    (binding.Precondition != null || binding.Condition != null))
                    throw new Unsupported($"Conditional assignment requires a mutable member: '{p.Name}'.");
                if (binding.ErrorCode != null && (binding.Precondition != null || binding.Condition != null || binding.PatchType != null))
                    throw new Unsupported($"Fallible conversion of '{p.Name}' must be unconditional.");
                if (d.Construct != null && binding.Kind != BindingKind.Ignored && binding.InitOnly)
                    throw new Unsupported($"Set '{p.Name}' in ConstructUsing and explicitly ignore it on the member map.");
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
            strategy = ChooseMappingStrategy(d, bindings, props, ctor ?? d.FactoryConstructor);
        }
        var active = bindings.Where(b => b.Kind != BindingKind.Ignored).ToArray();
        var update = !d.Target.IsValueType && !converted && active.Length != 0 && active.All(b => b.Writable && !b.InitOnly);
        if (d.Patch && !update) issues.Add(new(8, site, "Patch requires a reference destination with mutable properties."));
        if (d.Patch && !active.Any(b => b.PatchType != null)) issues.Add(new(10, site, "Patch cannot distinguish omitted fields. Use PatchValue<T>."));
        if (d.Patch && props.Any(p => p.GetMethod?.DeclaredAccessibility != Accessibility.Public && active.Any(b => b.Name == p.Name)))
            issues.Add(new(8, site, "Patch requires public getters to compare and restore values."));
        return new(site, new(d.Source.Full(), d.Target.Full()), d.Source.Name, d.Target.Name, d.Source.IsValueType,
            d.Source.Visible() && d.Target.Visible(), abstractTarget, update, d.Patch, d.Try, d.Projection, d.Clone, d.Strict,
            d.Construct, d.Convert, d.Converter, d.TryConverter, d.Before, d.After, d.Base, d.Includes.ToArray(),
            props.Select(p => p.Name).ToArray(), bindings.ToArray(), strategy, Enum: enumMap);
    }

    private MappingStrategy ChooseMappingStrategy(Definition d, List<MemberBindingPlan> bindings,
        IPropertySymbol[] target, IMethodSymbol? ctor)
    {
        if (d.Members.Count != 0 || d.Parameters.Count != 0 || d.Before != null || d.After != null ||
            d.Base != null || d.Includes.Count != 0 || d.Try || bindings.Count == 0 ||
            bindings.Any(b => b.Kind != BindingKind.Direct || b.PatchType != null)) return MappingStrategy.Standard;

        if (d.Target.IsReferenceType)
            return ctor != null && CanUseMemberInitializer(d, target, ctor, bindings)
                ? MappingStrategy.MemberInitializer : MappingStrategy.Standard;

        static bool Positional(INamedTypeSymbol type) => type.IsRecord && type.IsReadOnly && type.IsUnmanagedType &&
            type.DeclaringSyntaxReferences.Length == 1 &&
            type.DeclaringSyntaxReferences[0].GetSyntax() is RecordDeclarationSyntax
            {
                ParameterList: { } args, Members.Count: 0, AttributeLists.Count: 0
            } && args.Parameters.All(p => p.AttributeLists.Count == 0);

        if (d.Construct != null || !Positional(d.Source) || !Positional(d.Target)) return MappingStrategy.Standard;
        var source = d.Source.Canonical();
        static bool Primitive(IPropertySymbol member) => member.Type.SpecialType is
            SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Int32 or
            SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64 or
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Single or SpecialType.System_Double;
        if (!source.All(Primitive) || !target.All(Primitive)) return MappingStrategy.Standard;

        if (source.Length != target.Length || source.Length != bindings.Count) return MappingStrategy.Positional;
        for (var i = 0; i < source.Length; i++)
            if (source[i].Name != target[i].Name || !SymbolEqualityComparer.Default.Equals(source[i].Type, target[i].Type))
                return MappingStrategy.Positional;
        return MappingStrategy.Bitwise;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private bool CanSupply(Definition d, IParameterSymbol p, IPropertySymbol[] props, TypeMapPlanModel? forward)
    {
        bool CanConvert(ITypeSymbol type) => MatchEnum(type.Unwrap(), p.Type.Unwrap()) != null ||
            CollectionElements(type.Unwrap(), p.Type.Unwrap()) != null;
        var prop = props.FirstOrDefault(x => Same(x.Name, p.Name));
        if (d.Parameters.TryGetValue(p.Name, out var param) && param.From?.Body is ExpressionSyntax expr)
            return model.ClassifyConversion(expr, p.Type).IsImplicit ||
                model.GetTypeInfo(expr).Type is { } type && CanConvert(type);
        if (forward != null && prop != null && ReverseExpression(forward, prop.Name, prop.Type.Unwrap(), d.Source, out _, out _) != null) return true;
        if (prop != null && d.Members.TryGetValue(prop.Name, out var r) && !r.Ignore && r.From != null)
            return model.Compilation.ClassifyConversion(prop.Type, p.Type).IsImplicit;
        var path = d.Source.Path(p.Name);
        return path != null && (model.Compilation.ClassifyConversion(path.Last().MemberType(), p.Type).IsImplicit ||
            prop != null && SymbolEqualityComparer.Default.Equals(prop.Type, p.Type) &&
            (d.Try || path.Last().MemberType().IsPatch() || p.Type.SpecialType == SpecialType.None) ||
            CanConvert(path.Last().MemberType()));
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
        ITypeSymbol source;
        var maybeNull = false;
        if (rule?.From == null && forward != null &&
            ReverseExpression(forward, name, underlying, d.Source, out var sensitive, out var direct) is { } inverse)
        {
            b = b with { Kind = BindingKind.Custom, Sensitive = sensitive, Expression = inverse, Projection = inverse };
            if (direct == null) return b;
            source = direct;
        }
        else if (rule?.From is { } lambda)
        {
            var expr = (ExpressionSyntax)lambda.Body;
            var info = model.GetTypeInfo(expr);
            source = info.Type ?? info.ConvertedType ?? throw new Unsupported("Cannot infer source member type.");
            var memory = LambdaParameterRewriter.Rewrite(model, lambda);
            if (d.Projection) CheckProjection(expr, name);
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
            for (var i = 0; i < path.Length; i++)
            {
                var part = path[i];
                if (memory != "source" && (source.IsReferenceType || source.Optional()))
                {
                    if (i == path.Length - 1 && source.IsReferenceType && target.IsReferenceType &&
                        SymbolEqualityComparer.Default.Equals(part.MemberType(), target))
                        b = b with { Access = new(memory, part.Name.Id()) };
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
            b = b with
            {
                Expression = memory,
                Projection = projected,
                Kind = path.Length > 1 ? BindingKind.Flattened : BindingKind.Direct,
                StablePatch = source.IsPatch() && path.Length == 1 && path[0] is IPropertySymbol
                {
                    IsVirtual: false, IsOverride: false, IsAbstract: false, IsExtern: false, IsPartialDefinition: false,
                    SetMethod: null or { IsInitOnly: true }, GetMethod.DeclaringSyntaxReferences.Length: 1
                } property && SymbolEqualityComparer.Default.Equals(property.ContainingType, d.Source) &&
                    property.GetMethod.DeclaringSyntaxReferences[0].GetSyntax() is AccessorDeclarationSyntax
                    { Body: null, ExpressionBody: null }
            };
        }
        if (source.IsPatch())
        {
            source = ((INamedTypeSymbol)source).TypeArguments[0];
            b = b with { PatchType = source.Full() };
            maybeNull |= source.IsReferenceType && target.Optional();
            if (d.Projection) issues.Add(new(7, site, "A three-state patch cannot be translated to SQL."));
        }
        maybeNull |= source.Optional();
        b = b with { SourceNullable = maybeNull };
        if (rule?.Parse == true || d.Try && source.SpecialType == SpecialType.System_String && underlying.SpecialType != SpecialType.System_String)
        {
            if (!d.Try) throw new Unsupported("TryParseFrom requires EnableTryMap().", d.Reverse ? null : site);
            if (b.Fallback != null) throw new Unsupported("Apply the fallback in the input selector before parsing.");
            return b with { Kind = BindingKind.Parse, Parse = ParseMethod(underlying), ErrorCode = rule?.Error ?? "Map.Parse" + underlying.Name };
        }
        if (maybeNull && !target.Optional() && rule?.Substitute == null)
            issues.Add(new(4, site, $"'{name}' may be null. Supply a NullSubstitute."));
        var conversion = model.Compilation.ClassifyConversion(source.Unwrap(), underlying);
        var same = SymbolEqualityComparer.Default.Equals(source.Unwrap(), underlying);
        if (conversion.IsImplicit && (underlying.IsValueType || underlying.SpecialType == SpecialType.System_String || same && !d.Clone))
            return b;
        if (d.Try && conversion.IsNumeric)
            return b with { Kind = BindingKind.Numeric, ErrorCode = "Map.Overflow" + underlying.Name, Parse = source.Unwrap().Full() };
        var from = source.Unwrap();
        if (MatchEnum(from, underlying) is { } conversionPlan)
        {
            var fallible = d.Try && conversionPlan.Arms != null;
            return b with
            {
                Kind = BindingKind.Enum,
                Enum = conversionPlan,
                Registered = new(new(from.Full(), underlying.Full()), BindingKind.Nested),
                ErrorCode = fallible ? "Map.Enum" + underlying.Name : null
            };
        }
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
        if (from is INamedTypeSymbol fs && underlying is INamedTypeSymbol ft &&
            fs.OriginalDefinition.Full() == "global::System.Collections.Generic.Dictionary<TKey, TValue>" &&
            ft.OriginalDefinition.Full() == fs.OriginalDefinition.Full() && fs.TypeArguments[0].Full() == ft.TypeArguments[0].Full())
            return b with { Kind = BindingKind.Dictionary, Nested = new(fs.TypeArguments[1].Full(), ft.TypeArguments[1].Full()) };
        if (CollectionElements(from, underlying) is { } items)
        {
            var kind = underlying is IArrayTypeSymbol ? BindingKind.EnumerableToArray :
                from.OriginalDefinition.Full() == "global::System.Collections.Generic.List<T>" ? BindingKind.List : BindingKind.Enumerable;
            var pair = new Pair(items.Source.Full(), items.Target.Full());
            if (SymbolEqualityComparer.Default.Equals(items.Source, items.Target) && !d.Clone)
            {
                b = b with { Registered = new(pair, kind) };
                return conversion.IsImplicit ? b : b with { Kind = BindingKind.CopyCollection, Parse = underlying is IArrayTypeSymbol ? "ToArray" : "ToList" };
            }
            return b with { Kind = kind, Nested = pair };
        }
        return b with { Kind = BindingKind.Nested, Nested = new(from.Full(), underlying.Full()) };
    }

    private static (ITypeSymbol Source, ITypeSymbol Target)? CollectionElements(ITypeSymbol source, ITypeSymbol target)
    {
        var item = target switch
        {
            IArrayTypeSymbol { Rank: 1 } array => array.ElementType,
            INamedTypeSymbol { IsGenericType: true } named when named.OriginalDefinition.Full() is
                "global::System.Collections.Generic.List<T>" or "global::System.Collections.Generic.IReadOnlyList<T>" or
                "global::System.Collections.Generic.IList<T>" or "global::System.Collections.Generic.IEnumerable<T>" or
                "global::System.Collections.Generic.IReadOnlyCollection<T>" or "global::System.Collections.Generic.ICollection<T>"
                    => named.TypeArguments[0],
            _ => null
        };
        if (item == null) return null;
        if (source is IArrayTypeSymbol { Rank: 1 } input) return (input.ElementType, item);
        if (source is not INamedTypeSymbol { IsGenericType: true } type) return null;
        var sequences = type.AllInterfaces.Append(type)
            .Where(x => x.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T).ToArray();
        return sequences.Length == 1 ? (sequences[0].TypeArguments[0], item) : null;
    }

    private static EnumConversion? MatchEnum(ITypeSymbol source, ITypeSymbol target)
    {
        if (source is not INamedTypeSymbol { EnumUnderlyingType: { } from } ||
            target is not INamedTypeSymbol { EnumUnderlyingType: { } to }) return null;
        var fields = source.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue).ToArray();
        var names = target.GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue).ToDictionary(f => f.Name, StringComparer.Ordinal);
        if (fields.Length == 0) return null;
        var cast = SymbolEqualityComparer.Default.Equals(from, to) && fields.Length == names.Count;
        var values = new Dictionary<object, object>();
        var targets = new HashSet<object>();
        var arms = new List<string>();
        foreach (var field in fields)
        {
            if (!names.TryGetValue(field.Name, out var match)) return null;
            var key = field.ConstantValue!;
            var value = match.ConstantValue!;
            cast &= key.Equals(value);
            if (values.TryGetValue(key, out var previous))
            {
                if (!previous.Equals(value)) return null;
                continue;
            }
            if (!targets.Add(value)) return null;
            values.Add(key, value);
            arms.Add($"{source.Full()}.{field.Name.Id()} => {target.Full()}.{field.Name.Id()}, ");
        }
        return new(target.Full(), cast ? null : string.Concat(arms));
    }

    private string? ReverseExpression(TypeMapPlanModel forward, string name, ITypeSymbol underlying, ITypeSymbol source,
        out bool sensitive, out ITypeSymbol? direct)
    {
        bool CanRead(string member, ITypeSymbol target) => source.Path(member)?.Last().MemberType() is { } type &&
            model.Compilation.ClassifyConversion(type, target).IsImplicit;
        direct = null;
        var paths = forward.Bindings.AsImmutableArray().Where(b => b.Kind != BindingKind.Ignored && b.Condition == null && b.Precondition == null &&
            b.Fallback == null && b.PatchType == null).Select(b => (b.Name, Path: b.Expression.Replace("?.", ".").Split('.')))
            .Where(x => x.Path.Length >= 2 && x.Path[0] == "source" && x.Path[1] == name.Id()).ToArray();
        sensitive = paths.Any(x => source.Path(x.Name)?.Any(Symbols.Sensitive) == true);
        string expr;
        if (paths.Length == 1 && paths[0].Path.Length == 2)
        {
            direct = source.Path(paths[0].Name)?.Last().MemberType();
            expr = "source." + paths[0].Name.Id();
        }
        else if (paths.Length > 0 && paths.All(x => x.Path.Length == 3 &&
            underlying.Canonical().Any(p => p.Name.Id() == x.Path[2] && p.SetMethod?.DeclaredAccessibility == Accessibility.Public &&
                CanRead(x.Name, p.Type))))
        {
            if (underlying is not INamedTypeSymbol type || paths.GroupBy(x => x.Path[2]).Any(g => g.Count() > 1)) return null;
            var ctor = type.InstanceConstructors.Where(c => c.DeclaredAccessibility == Accessibility.Public &&
                c.Parameters.All(p => paths.Any(x => Same(x.Path[2], p.Name.Id()) && CanRead(x.Name, p.Type))))
                .OrderByDescending(c => c.Parameters.Length).FirstOrDefault();
            if (ctor == null) return null;
            var args = ctor.Parameters.Select(p => "source." + paths.First(x => Same(x.Path[2], p.Name.Id())).Name.Id());
            var fields = paths.Where(x => !ctor.Parameters.Any(p => Same(x.Path[2], p.Name.Id())))
                .Select(x => x.Path[2] + " = source." + x.Name.Id()).ToArray();
            expr = $"new {underlying.Full()}({string.Join(", ", args)})";
            if (fields.Length > 0) expr += " { " + string.Join(", ", fields) + " }";
        }
        else return null;
        return expr;
    }

    private void CheckProjection(ExpressionSyntax expr, string name)
    {
        if (expr.DescendantNodesAndSelf().Any(n => n is SwitchExpressionSyntax or AssignmentExpressionSyntax
                or IsPatternExpressionSyntax or ThrowExpressionSyntax or ElementBindingExpressionSyntax ||
                n is InvocationExpressionSyntax call && Method(call).ContainingType.SpecialType is not
                    (SpecialType.System_String or SpecialType.System_Decimal) && Method(call).ContainingType.Full() != "global::System.Math"))
            throw new Unsupported($"'{name}' contains a non-projectable expression.");
    }

    private static string ParseMethod(ITypeSymbol type)
    {
        if (type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Decimal)
            return "global::ZenMapper.Internal.MapConversion.Try" + type.Name;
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
