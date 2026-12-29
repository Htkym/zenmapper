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
using Microsoft.CodeAnalysis.Editing;

namespace ZenMapper.CodeFixes;

[ExportCodeFixProvider(LanguageNames.CSharp, Name = nameof(AutoMapperProfileMigrationCodeFixProvider)), Shared]
public sealed class AutoMapperProfileMigrationCodeFixProvider : CodeFixProvider
{
    public override ImmutableArray<string> FixableDiagnosticIds => ["ZMAP0013"];

    public override FixAllProvider GetFixAllProvider() => FixAllProvider.Create(
        async (context, document, diagnostics) => await MigrateAsync(document, diagnostics, context.CancellationToken).ConfigureAwait(false));

    public override async Task RegisterCodeFixesAsync(CodeFixContext context)
    {
        foreach (var diagnostic in context.Diagnostics)
        {
            if (diagnostic.Properties.ContainsKey("Manual")) continue;
            var migrated = await MigrateAsync(context.Document, [diagnostic], context.CancellationToken).ConfigureAwait(false);
            if (migrated == context.Document) continue;
            context.RegisterCodeFix(CodeAction.Create("Migrate profile to ZenMapper",
                _ => Task.FromResult(migrated),
                nameof(AutoMapperProfileMigrationCodeFixProvider)), diagnostic);
        }
    }

    private static async Task<Document> MigrateAsync(Document document, ImmutableArray<Diagnostic> diagnostics,
        CancellationToken token)
    {
        var root = await document.GetSyntaxRootAsync(token).ConfigureAwait(false);
        if (root is null) return document;
        var eligible = diagnostics.Where(d => !d.Properties.ContainsKey("Manual")).OrderBy(d => d.Location.SourceSpan.Start).ToArray();
        var bases = eligible.Select(d => root.FindNode(d.Location.SourceSpan, getInnermostNodeForTie: true))
            .OfType<TypeSyntax>().ToArray();
        if (bases.Length == 0 || bases.Length != eligible.Length) return document;

        var marker = new SyntaxAnnotation();
        var migrated = document.WithSyntaxRoot(root.ReplaceNodes(bases,
            (_, current) => SyntaxFactory.ParseTypeName("global::ZenMapper.Profile")
                .WithTriviaFrom(current).WithAdditionalAnnotations(marker)));
        var model = await migrated.GetSemanticModelAsync(token).ConfigureAwait(false);
        if (model is null) return document;
        var source = model.SyntaxTree;
        var syntax = await source.GetRootAsync(token).ConfigureAwait(false);
        if (source.Options is CSharpParseOptions { DocumentationMode: DocumentationMode.None } options)
        {
            var text = await source.GetTextAsync(token).ConfigureAwait(false);
            var tree = CSharpSyntaxTree.ParseText(text, options.WithDocumentationMode(DocumentationMode.Parse), source.FilePath, token);
            model = model.Compilation.ReplaceSyntaxTree(source, tree).GetSemanticModel(tree);
        }
        var checks = model.GetDiagnostics(cancellationToken: token);
        var errors = checks.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Location.SourceSpan).ToArray();
        if (errors.Length > 0)
        {
            var classes = syntax.GetAnnotatedNodes(marker).Select(n => n.FirstAncestorOrSelf<ClassDeclarationSyntax>()).ToArray();
            var valid = eligible.Where((_, i) => classes[i] is { } type && !errors.Any(type.Span.Contains)).ToImmutableArray();
            if (valid.Length < eligible.Length) return await MigrateAsync(document, valid, token).ConfigureAwait(false);
        }
        var unused = checks.Where(d => d.Id == "CS8019").Select(d => d.Location.SourceSpan).ToImmutableHashSet();
        var editor = new SyntaxEditor(syntax, document.Project.Solution.Services);
        var scopes = syntax.GetAnnotatedNodes(marker).SelectMany(n => n.Ancestors())
            .Where(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).Distinct();
        foreach (var scope in scopes)
        {
            var imports = scope.ChildNodes().OfType<UsingDirectiveSyntax>().ToArray();
            bool imported = imports.Any(u => u.Alias is null && u.Name?.ToString() is "ZenMapper" or "global::ZenMapper");
            foreach (var directive in imports)
            {
                if (!directive.GlobalKeyword.IsKind(SyntaxKind.None) || !unused.Contains(directive.Span) ||
                    directive.Name?.ToString() is not ("AutoMapper" or "global::AutoMapper" or "AutoMapper.Profile")) continue;
                if (imported || directive.Alias != null || !directive.StaticKeyword.IsKind(SyntaxKind.None))
                {
                    editor.RemoveNode(directive, SyntaxRemoveOptions.KeepExteriorTrivia);
                }
                else
                {
                    var name = SyntaxFactory.IdentifierName("ZenMapper").WithTriviaFrom(directive.Name);
                    editor.ReplaceNode(directive, directive.WithName(name));
                    imported = true;
                }
            }
        }
        return migrated.WithSyntaxRoot(editor.GetChangedRoot());
    }
}
