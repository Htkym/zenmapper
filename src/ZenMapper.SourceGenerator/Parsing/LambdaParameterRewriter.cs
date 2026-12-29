using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.SourceGenerator;

internal sealed class LambdaParameterRewriter(SemanticModel model, ISymbol[] parameters, bool project) : CSharpSyntaxRewriter
{
    private string? receiver;
    private static readonly string[] Names = ["source", "destination", "candidate"];

    public static string Rewrite(SemanticModel model, LambdaExpressionSyntax lambda, bool projection = false)
    {
        var method = (IMethodSymbol?)model.GetSymbolInfo(lambda).Symbol;
        if (method == null) throw new Unsupported("Cannot determine lambda parameters.");
        var visitor = new LambdaParameterRewriter(model, method.Parameters.Cast<ISymbol>().ToArray(), projection);
        return visitor.Visit(lambda.Body)!.WithoutTrivia().NormalizeWhitespace().ToFullString();
    }

    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node)
    {
        var symbol = model.GetSymbolInfo(node).Symbol;
        if (symbol != null)
        {
            for (int i = 0; i < parameters.Length; i++)
                if (SymbolEqualityComparer.Default.Equals(symbol, parameters[i]))
                    return SyntaxFactory.IdentifierName(Names[i]).WithTriviaFrom(node);
            if (symbol is ILocalSymbol or IParameterSymbol)
            {
                if (!symbol.DeclaringSyntaxReferences.Any(r => node.Ancestors().OfType<LambdaExpressionSyntax>()
                    .Any(l => l.Span.Contains(r.Span)))) throw new Unsupported("Captured variables are not allowed in profiles.");
            }
            if (node.Parent is not MemberAccessExpressionSyntax { Name: var name } || name != node)
            {
                if (symbol is INamedTypeSymbol type && node.Parent is not QualifiedNameSyntax)
                    return SyntaxFactory.ParseName(type.Full()).WithTriviaFrom(node);
                if (symbol is { IsStatic: true, ContainingType: not null } && node.Parent is not MemberBindingExpressionSyntax &&
                    symbol is IFieldSymbol or IPropertySymbol or IMethodSymbol)
                    return SyntaxFactory.ParseExpression(symbol.ContainingType.Full() + "." + node.Identifier.Text).WithTriviaFrom(node);
            }
        }
        return base.VisitIdentifierName(node);
    }

    public override SyntaxNode? VisitMemberBindingExpression(MemberBindingExpressionSyntax node)
        => receiver == null ? base.VisitMemberBindingExpression(node) :
            SyntaxFactory.ParseExpression(receiver + "." + node.Name).WithTriviaFrom(node);

    public override SyntaxNode? VisitConditionalAccessExpression(ConditionalAccessExpressionSyntax node)
    {
        if (!project) return base.VisitConditionalAccessExpression(node);
        var prefix = Visit(node.Expression)!.ToString();
        var saved = receiver;
        receiver = prefix + (model.GetTypeInfo(node.Expression).Type?.IsValueType == true ? ".Value" : "");
        var body = Visit(node.WhenNotNull);
        receiver = saved;
        var type = model.GetTypeInfo(node).Type!;
        return SyntaxFactory.ParseExpression($"({prefix} != null ? {body} : default({type.Full()}))").WithTriviaFrom(node);
    }

    public override SyntaxNode? VisitThisExpression(ThisExpressionSyntax node) =>
        throw new Unsupported("Profile instances cannot be captured.");
}

internal sealed class Unsupported(string message, Site? missingTryMap = null) : Exception(message)
{
    public Site? MissingTryMap { get; } = missingTryMap;
}
