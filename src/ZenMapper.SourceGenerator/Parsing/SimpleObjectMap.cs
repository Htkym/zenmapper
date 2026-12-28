using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.SourceGenerator;

internal sealed partial class ProfileSyntaxParser
{
    private bool CanUseMemberInitializer(Definition d, IPropertySymbol[] target, IMethodSymbol ctor, List<MemberBindingPlan> bindings)
    {
        var count = bindings.Count;
        if (d.Projection || d.Patch || d.Clone || d.Reverse || count != target.Length ||
            !PlainClass(d.Source) || !PlainClass(d.Target)) return false;

        var empty = d.Target.InstanceConstructors.FirstOrDefault(c => c.Parameters.IsEmpty);
        if (empty == null || empty.DeclaredAccessibility != Accessibility.Public ||
            !empty.IsImplicitlyDeclared && Body(empty) is not { Statements.Count: 0 }) return false;
        var assignments = Body(ctor)?.Statements ?? default;
        if (!ctor.Parameters.IsEmpty && (ctor.Parameters.Length != count || assignments.Count != count))
            return false;

        var source = d.Source.Canonical();
        if (source.Length != count) return false;
        for (var i = 0; i < count; i++)
        {
            var b = bindings[i];
            if (source[i].Name != b.Name || target[i].Name != b.Name ||
                !PlainProperty(source[i]) || !PlainProperty(target[i]) ||
                !SymbolEqualityComparer.IncludeNullability.Equals(source[i].Type, target[i].Type)) return false;

            if (ctor.Parameters.IsEmpty) continue;
            var parameter = ctor.Parameters[i];
            if (b.Argument != i || parameter.RefKind != RefKind.None || parameter.IsOptional || parameter.IsParams ||
                !parameter.GetAttributes().IsEmpty ||
                !SymbolEqualityComparer.IncludeNullability.Equals(target[i].Type, parameter.Type) ||
                assignments[i] is not ExpressionStatementSyntax
                {
                    Expression: AssignmentExpressionSyntax
                    {
                        Left: MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name.Identifier.ValueText: var name },
                        Right: IdentifierNameSyntax { Identifier.ValueText: var value }
                    } assignment
                } || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) ||
                name != b.Name || value != parameter.Name) return false;
        }
        return true;

        bool PlainClass(INamedTypeSymbol type) =>
            type.IsSealed && type.ContainingType == null && !type.IsGenericType &&
            SymbolEqualityComparer.Default.Equals(model.Compilation.Assembly, type.ContainingAssembly) &&
            type.DeclaringSyntaxReferences.Length == 1 &&
            type.DeclaringSyntaxReferences[0].GetSyntax() is ClassDeclarationSyntax
            {
                ParameterList: null, BaseList: null, AttributeLists.Count: 0
            } syntax && !syntax.Modifiers.Any(SyntaxKind.PartialKeyword) &&
            syntax.Members.Count == count + type.InstanceConstructors.Count(c => !c.IsImplicitlyDeclared);

        static BlockSyntax? Body(IMethodSymbol method) =>
            method.DeclaringSyntaxReferences.Length == 1 &&
            method.DeclaringSyntaxReferences[0].GetSyntax() is ConstructorDeclarationSyntax
            {
                Initializer: null, AttributeLists.Count: 0
            } syntax ? syntax.Body : null;

        static bool PlainProperty(IPropertySymbol property) =>
            property.Type.SpecialType is not (SpecialType.None or SpecialType.System_Object) &&
            property is
            {
                IsRequired: false, GetMethod.DeclaredAccessibility: Accessibility.Public,
                SetMethod: { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false }
            } &&
            property.DeclaringSyntaxReferences.Length == 1 &&
            property.DeclaringSyntaxReferences[0].GetSyntax() is PropertyDeclarationSyntax
            {
                AttributeLists.Count: 0, AccessorList.Accessors: { Count: 2 } accessors
            } syntax && accessors.All(a => a.Body == null && a.ExpressionBody == null && a.AttributeLists.Count == 0) &&
            (syntax.Initializer == null || property.Type.SpecialType == SpecialType.System_String &&
                syntax.Initializer.Value.IsKind(SyntaxKind.StringLiteralExpression));
    }
}
