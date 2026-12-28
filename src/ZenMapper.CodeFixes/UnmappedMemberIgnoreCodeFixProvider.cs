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

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(UnmappedMemberIgnoreCodeFixProvider)), Shared]
public sealed class UnmappedMemberIgnoreCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["ZMAP0001"];

    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(
        async (context, document, diagnostics) => await IgnoreAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false));

    public override Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (!diagnostic.Properties.TryGetValue("Member", out var member) || member is null) continue;
            context.RegisterCodeFix(CodeAction.Create($"Ignore unmapped member '{member}'",
                ct => IgnoreAsync(context.Document, [diagnostic], ct),
                nameof(UnmappedMemberIgnoreCodeFixProvider)), diagnostic);
        }
        return Task.CompletedTask;
    }

    private static async Task<Document> IgnoreAsync(Document document, ImmutableArray<Diagnostic> diagnostics,
        CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root is null) return document;
        var members = diagnostics.Where(d => d.Properties.ContainsKey("Member"))
            .ToLookup(d => d.Location.SourceSpan, d => d.Properties["Member"]!);
        var chains = members.Select(g => root.FindNode(g.Key)).OfType<InvocationExpressionSyntax>();
        var updated = root.ReplaceNodes(chains, (original, current) =>
        {
            var chain = current.WithoutTrailingTrivia();
            foreach (var name in members[original.Span].Distinct().OrderBy(n => n, System.StringComparer.Ordinal))
            {
                var property = SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;
                chain = SyntaxFactory.InvocationExpression(
                    SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, chain,
                        SyntaxFactory.IdentifierName("ForMember")),
                    SyntaxFactory.ParseArgumentList($"(d => d.{property}, o => o.Ignore())"));
            }
            return chain.WithTrailingTrivia(current.GetTrailingTrivia());
        });
        return document.WithSyntaxRoot(updated);
    }
}
