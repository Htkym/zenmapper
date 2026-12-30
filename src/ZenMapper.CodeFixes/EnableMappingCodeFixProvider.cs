using System.Collections.Generic;
using System.Collections.Immutable;
using System.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(EnableMappingCodeFixProvider)), Shared]
public sealed class EnableMappingCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["ZMAP0002", "ZMAP0003", "ZMAP0007", "ZMAP0008"];

    public override FixAllProvider? GetFixAllProvider() => null;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue("Enable", out var option) ||
                option is not ("EnableProjection" or "EnablePatch" or "EnableTryMap")) continue;
            var token = context.CancellationToken;
            var declaration = diagnostic.Id == "ZMAP0002";
            var chain = declaration
                ? (await context.Document.GetSyntaxRootAsync(token).ConfigureAwait(false))?.FindNode(diagnostic.Location.SourceSpan)
                    as InvocationExpressionSyntax
                : await FindMapAsync(context.Document, diagnostic, token).ConfigureAwait(false);
            if (chain == null || context.Document.Project.GetDocument(chain.SyntaxTree) is not { } profile) continue;
            var root = await chain.SyntaxTree.GetRootAsync(token).ConfigureAwait(false);
            var enabled = SyntaxFactory.InvocationExpression(SyntaxFactory.MemberAccessExpression(
                SyntaxKind.SimpleMemberAccessExpression, chain.WithoutTrailingTrivia(), SyntaxFactory.IdentifierName(option)))
                .WithTrailingTrivia(chain.GetTrailingTrivia());
            var changed = profile.WithSyntaxRoot(root.ReplaceNode(chain, enabled));
            var model = await changed.GetSemanticModelAsync(token).ConfigureAwait(false);
            if (model == null) continue;
            if (declaration)
            {
                if (option != "EnableTryMap" || model.GetEnclosingSymbol(chain.SpanStart, token)?.ContainingType is not { } owner ||
                    model.Compilation.GetTypeByMetadataName(owner.ToDisplayString() + "Maps") == null) continue;
            }
            else if (!diagnostic.Properties.TryGetValue("Route", out var route) ||
                model.Compilation.GetTypeByMetadataName(diagnostic.Properties["Mapper"]!)?.Interfaces.Any(i =>
                    i.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) == route) != true) continue;
            context.RegisterCodeFix(CodeAction.Create($"Add .{option}() to the map",
                _ => Task.FromResult(changed.Project.Solution), option), diagnostic);
        }
    }

    private static async Task<InvocationExpressionSyntax?> FindMapAsync(Document document, Diagnostic diagnostic,
        CancellationToken token)
    {
        var model = await document.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (model == null || !diagnostic.Properties.TryGetValue("Mapper", out var name) || name == null ||
            model.Compilation.GetTypeByMetadataName(name) is not { } mapper ||
            model.Compilation.GetTypeByMetadataName("ZenMapper.Profile") is not { } profile ||
            model.GetSymbolInfo(model.SyntaxTree.GetRoot(token).FindNode(diagnostic.Location.SourceSpan), token).Symbol
                is not IMethodSymbol { Arity: 2 } method) return null;
        var selected = mapper.GetAttributes()
            .Where(a => a.AttributeClass?.ToDisplayString() == "ZenMapper.ZenMapperCompositionAttribute")
            .SelectMany(a => a.ConstructorArguments).Where(a => a.Kind == TypedConstantKind.Array && !a.IsNull)
            .SelectMany(a => a.Values).Select(a => a.Value).OfType<INamedTypeSymbol>().ToArray();
        var profiles = selected.Length == 0 ? Profiles(model.Compilation.Assembly.GlobalNamespace, profile) : selected;
        InvocationExpressionSyntax? match = null;
        foreach (var type in profiles)
        {
            foreach (var reference in type.InstanceConstructors.SelectMany(c => c.DeclaringSyntaxReferences))
            {
                if (document.Project.GetDocument(reference.SyntaxTree) is not { } source ||
                    await reference.GetSyntaxAsync(token).ConfigureAwait(false) is not ConstructorDeclarationSyntax constructor) continue;
                var semantic = await source.GetSemanticModelAsync(token).ConfigureAwait(false);
                if (semantic == null) return null;
                foreach (var call in constructor.DescendantNodes(n => n is not ArgumentListSyntax).OfType<InvocationExpressionSyntax>())
                {
                    if (call.Parent is not (ExpressionStatementSyntax or ArrowExpressionClauseSyntax or
                        MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ReverseMap" })) continue;
                    if (semantic.GetTypeInfo(call, token).Type is not INamedTypeSymbol
                        { Name: "MapExpression" or "ReverseMapExpression", Arity: 2 } route ||
                        route.ContainingNamespace.ToDisplayString() != "ZenMapper" ||
                        !route.TypeArguments.SequenceEqual<ITypeSymbol>(method.TypeArguments, SymbolEqualityComparer.Default)) continue;
                    if (match != null || !route.GetMembers(diagnostic.Properties["Enable"]!).Any()) return null;
                    match = call;
                }
            }
        }
        return match;
    }

    private static IEnumerable<INamedTypeSymbol> Profiles(INamespaceSymbol ns, INamedTypeSymbol profile)
    {
        foreach (var type in ns.GetTypeMembers())
            if (!type.IsAbstract)
                for (var parent = type.BaseType; parent != null; parent = parent.BaseType)
                    if (SymbolEqualityComparer.Default.Equals(parent, profile)) yield return type;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var type in Profiles(child, profile)) yield return type;
    }
}
