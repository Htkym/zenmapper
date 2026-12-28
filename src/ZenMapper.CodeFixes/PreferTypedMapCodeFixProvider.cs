using System.Collections.Immutable;
using System.Composition;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(PreferTypedMapCodeFixProvider)), Shared]
public sealed class PreferTypedMapCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["ZMAP0014"];

    public override FixAllProvider GetFixAllProvider() => WellKnownFixAllProviders.BatchFixer;

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        var diagnostic = context.Diagnostics[0];
        var root = await context.Document.GetSyntaxRootAsync(context.CancellationToken).ConfigureAwait(false);
        if (!diagnostic.Properties.TryGetValue("Source", out var type) || type is null ||
            root?.FindNode(context.Span, getInnermostNodeForTie: true) is not GenericNameSyntax { Arity: 1 } name) return;

        var list = name.TypeArgumentList;
        var source = SyntaxFactory.ParseTypeName(type);
        var changed = list.WithArguments(list.Arguments.Insert(0, source))
            .WithAdditionalAnnotations(Microsoft.CodeAnalysis.Formatting.Formatter.Annotation);
        context.RegisterCodeFix(CodeAction.Create("Use typed Map<TSource, TDestination>",
            _ => Task.FromResult(context.Document.WithSyntaxRoot(root.ReplaceNode(list, changed))),
            nameof(PreferTypedMapCodeFixProvider)), diagnostic);
    }
}
