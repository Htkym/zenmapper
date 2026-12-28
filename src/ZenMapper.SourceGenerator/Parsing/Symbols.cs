using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace ZenMapper.SourceGenerator;

internal static class Symbols
{
    public static string Full(this ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    public static string Space(this INamedTypeSymbol type) => type.ContainingNamespace.IsGlobalNamespace
        ? "" : type.ContainingNamespace.ToDisplayString();

    public static bool Visible(this ITypeSymbol type) => type.DeclaredAccessibility == Accessibility.Public &&
        (type.ContainingType == null || type.ContainingType.Visible()) &&
        (type is not INamedTypeSymbol named || named.TypeArguments.All(Visible));

    public static string Id(this string name) => SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

    public static bool Optional(this ITypeSymbol type) => type.NullableAnnotation == NullableAnnotation.Annotated ||
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

    public static ITypeSymbol Unwrap(this ITypeSymbol type) =>
        type is INamedTypeSymbol n && n.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? n.TypeArguments[0] : type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

    public static bool IsPatch(this ITypeSymbol type) => type.OriginalDefinition.Full() == "global::ZenMapper.PatchValue<T>";

    public static bool Sensitive(this ISymbol symbol)
    {
        for (ISymbol? current = symbol; current != null; current = (current as IPropertySymbol)?.OverriddenProperty)
        {
            if (current.GetAttributes().Any(a => a.AttributeClass?.Full() == "global::ZenMapper.MapSensitiveAttribute"))
                return true;
        }
        return false;
    }

    public static IEnumerable<IPropertySymbol> Properties(this ITypeSymbol type)
    {
        if (type.BaseType is { } parent && parent.SpecialType != SpecialType.System_Object)
            foreach (var item in parent.Properties()) yield return item;
        if (type.TypeKind == TypeKind.Interface)
            foreach (var item in type.Interfaces.SelectMany(Properties)) yield return item;
        foreach (var item in type.GetMembers().OfType<IPropertySymbol>())
            if (item is { IsStatic: false, IsIndexer: false, DeclaredAccessibility: Accessibility.Public }) yield return item;
    }

    public static IPropertySymbol[] Canonical(this ITypeSymbol type) =>
        type.Properties().GroupBy(p => p.Name, StringComparer.Ordinal).Select(g => g.Last()).ToArray();

    public static ISymbol[]? Path(this ITypeSymbol type, string name)
    {
        var members = type.Properties().Where(p => p.GetMethod?.DeclaredAccessibility == Accessibility.Public)
            .Cast<ISymbol>().Concat(type.GetMembers().OfType<IFieldSymbol>()
                .Where(f => !f.IsStatic && f.DeclaredAccessibility == Accessibility.Public)).Reverse().ToArray();
        var exact = members.FirstOrDefault(m => m.Name == name) ??
            members.FirstOrDefault(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return [exact];
        foreach (var member in members.OrderByDescending(m => m.Name.Length))
        {
            var len = member.Name.Length;
            if (len >= name.Length || !char.IsUpper(name[len]) || !name.StartsWith(member.Name, StringComparison.OrdinalIgnoreCase)) continue;
            var tail = member.MemberType().Unwrap().Path(name.Substring(len));
            if (tail != null) return [member, .. tail];
        }
        return null;
    }

    public static ITypeSymbol MemberType(this ISymbol member) => member is IPropertySymbol p ? p.Type : ((IFieldSymbol)member).Type;
}
