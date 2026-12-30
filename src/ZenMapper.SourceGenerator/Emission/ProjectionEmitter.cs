using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.SourceGenerator;

internal sealed partial class DirectMapEmitter
{
    private void EmitProjection()
    {
        var name = route.PairName + "Projection";
        var type = $"global::System.Linq.Expressions.Expression<Func<{map.Source}, {map.Target}>>";
        code.Open($"private static class {name}Cache");
        code.Line($"internal static readonly {type} Value = static source => {Projection(route, "source")};");
        code.Close();
        code.Summary($"Gets the query projection defined by {route.Owner.Name}.");
        code.Line($"{route.Visibility} static {type} {name} => {name}Cache.Value;");
    }

    private static string Projection(Route r, string receiver)
    {
        var m = r.Map;
        string Replace(string expression)
        {
            if (receiver == "source") return expression;
            var root = SyntaxFactory.ParseExpression(expression);
            return root.ReplaceNodes(root.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Where(n =>
                n.Identifier.ValueText == "source" && (n.Parent is not MemberAccessExpressionSyntax access || access.Name != n)),
                (_, _) => SyntaxFactory.ParseExpression(receiver)).ToString();
        }
        if (m.Convert != null) return Replace(m.Convert);
        string Read(MemberBindingPlan b)
        {
            var expr = Replace(b.Projection);
            if (b.Enum != null) expr = b.Enum.Apply(expr, b.SourceNullable);
            if (b.Nested is { } key)
            {
                var child = r.Dependencies[key];
                var input = b.SourceNullable && child.Map.ValueSource ? $"({expr}).Value" : $"({expr})!";
                var mapped = Projection(child, input);
                var empty = b.ValueType ? $"default({b.Underlying}?)" : "default";
                expr = b.SourceNullable ? $"(({expr}) != null ? {mapped} : {empty})" : mapped;
            }
            if (b.Fallback != null && (b.SourceNullable || !b.ValueType)) expr = $"(({expr}) ?? {b.Fallback})";
            else if (!b.Nullable && b.SourceNullable) expr = b.ValueType ? $"(({expr}) ?? default)" : $"({expr})!";
            return expr;
        }
        var active = m.Bindings.AsImmutableArray().Where(b => b.Kind != BindingKind.Ignored).ToArray();
        var ctor = m.Construct == null
            ? $"new {m.Target}({string.Join(", ", active.Where(b => b.Argument >= 0).OrderBy(b => b.Argument).Select(Read))})"
            : Replace(m.Construct);
        var fields = active.Where(b => b.Argument < 0 || b.Required).Select(b => b.Name.Id() + " = " + Read(b)).ToArray();
        return fields.Length == 0 ? ctor : ctor + " { " + string.Join(", ", fields) + " }";
    }

    private static void Projector(Code code, Route route)
    {
        var map = route.Map;
        var name = route.PairName;
        code.Open($"{route.Visibility} readonly struct {route.ProjectorAlias ?? name}Projector : global::ZenMapper.ITypedProjector<{map.Source}, {map.Target}>");
        code.Summary($"Gets the query projection defined by {route.Owner.Name}.");
        code.Line($"public static global::System.Linq.Expressions.Expression<Func<{map.Source}, {map.Target}>> Projection => {route.Prefix}{name}Projection;");
        code.Close();
    }
}
