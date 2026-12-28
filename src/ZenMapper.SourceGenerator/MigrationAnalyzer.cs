using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace ZenMapper.SourceGenerator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MigrationAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
        [Diagnostics.Get(2), Diagnostics.Get(13), Diagnostics.Get(14)];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.RegisterCompilationStartAction(start =>
        {
            if (start.Compilation.GetTypeByMetadataName("AutoMapper.Profile") is { } profile)
                start.RegisterSyntaxNodeAction(c => CheckProfile(c, profile), SyntaxKind.ClassDeclaration);

            var methods = start.Compilation.GetTypeByMetadataName("ZenMapper.IMapper")?
                .GetMembers("Map").OfType<IMethodSymbol>().ToArray();
            if (methods?.FirstOrDefault(m => m.Arity == 1) is { } untyped &&
                methods.Any(m => m.Arity == 2))
                start.RegisterSyntaxNodeAction(c => CheckMap(c, untyped), SyntaxKind.InvocationExpression);
        });
    }

    private static void CheckMap(SyntaxNodeAnalysisContext context, IMethodSymbol untyped)
    {
        var call = (InvocationExpressionSyntax)context.Node;
        if (call.ArgumentList.Arguments.Count != 1) return;
        var name = call.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name,
            MemberBindingExpressionSyntax binding => binding.Name,
            _ => null
        };
        if (name is not GenericNameSyntax { Identifier.ValueText: "Map", Arity: 1 } generic) return;

        var model = context.SemanticModel;
        var token = context.CancellationToken;
        if (model.GetSymbolInfo(call, token).Symbol is not IMethodSymbol method) return;
        var symbols = SymbolEqualityComparer.Default;
        if (!symbols.Equals(method.OriginalDefinition, untyped) &&
            (!symbols.Equals(method.OriginalDefinition, method.ContainingType.FindImplementationForInterfaceMember(untyped)) ||
             !method.ContainingType.GetMembers("Map").OfType<IMethodSymbol>().Any(IsTypedMap))) return;

        var source = model.GetTypeInfo(call.ArgumentList.Arguments[0].Expression, token).Type;
        if (source is null || source.SpecialType == SpecialType.System_Object || source.IsAbstract ||
            source.TypeKind is TypeKind.Dynamic or TypeKind.TypeParameter or TypeKind.Interface ||
            !CanName(source)) return;
        var type = source.ToMinimalDisplayString(model, name.SpanStart);
        context.ReportDiagnostic(Diagnostic.Create(Diagnostics.Get(14), name.GetLocation(),
            ImmutableDictionary<string, string?>.Empty.Add("Source", type),
            $"Use Map<{type}, {generic.TypeArgumentList.Arguments[0]}> for typed dispatch"));
    }

    private static bool IsTypedMap(IMethodSymbol method) =>
        method is { Arity: 2, DeclaredAccessibility: Accessibility.Public, IsStatic: false, Parameters.Length: 1 } &&
        method.Parameters[0].RefKind == RefKind.In &&
        SymbolEqualityComparer.Default.Equals(method.Parameters[0].Type, method.TypeParameters[0]) &&
        SymbolEqualityComparer.Default.Equals(method.ReturnType, method.TypeParameters[1]);

    private static bool CanName(ITypeSymbol type) => type switch
    {
        IArrayTypeSymbol array => CanName(array.ElementType),
        INamedTypeSymbol named => !named.IsAnonymousType && named.TypeKind != TypeKind.Error && named.TypeArguments.All(CanName),
        _ => true
    };

    private static void CheckProfile(SyntaxNodeAnalysisContext context, INamedTypeSymbol profile)
    {
        var type = (ClassDeclarationSyntax)context.Node;
        if (type.BaseList?.Types.FirstOrDefault()?.Type is not { } baseType ||
            !SymbolEqualityComparer.Default.Equals(
                context.SemanticModel.GetTypeInfo(baseType, context.CancellationToken).Type, profile)) return;

        var constructors = type.Members.OfType<ConstructorDeclarationSyntax>()
            .Where(c => !c.Modifiers.Any(SyntaxKind.StaticKeyword)).ToArray();
        bool supported = constructors.Length == 1 && type.Parent is not TypeDeclarationSyntax &&
            type.TypeParameterList is null && type.ParameterList is null &&
            !type.Modifiers.Any(m => m.Kind() is SyntaxKind.AbstractKeyword or SyntaxKind.FileKeyword or SyntaxKind.PartialKeyword);
        foreach (var constructor in constructors)
        {
            supported &= constructor.Initializer is null && constructor.ParameterList.Parameters.Count == 0;
            if (constructor.ExpressionBody is { } body && !CheckChain(context, body.Expression, profile, ref supported))
                return;
            if (constructor.Body is null) continue;
            foreach (var statement in constructor.Body.Statements)
                if (!CheckChain(context, statement, profile, ref supported)) return;
        }

        var properties = supported ? ImmutableDictionary<string, string?>.Empty :
            ImmutableDictionary<string, string?>.Empty.Add("Manual", "true");
        context.ReportDiagnostic(Diagnostic.Create(Diagnostics.Get(13), baseType.GetLocation(), properties,
            supported ? "Migrate this profile to ZenMapper" : "Review this profile manually before migrating to ZenMapper"));
    }

    private static bool CheckChain(SyntaxNodeAnalysisContext context, SyntaxNode node,
        INamedTypeSymbol profile, ref bool supported)
    {
        var expression = node is ExpressionStatementSyntax statement ? statement.Expression : node;
        while (expression is InvocationExpressionSyntax call)
        {
            if (context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol is IMethodSymbol method &&
                method.Name == "CreateMap" && SymbolEqualityComparer.Default.Equals(method.ContainingType, profile))
            {
                if (method.Arity != 2) break;
                supported &= call.ArgumentList.Arguments.Count == 0 && call.Expression is GenericNameSyntax;
                return true;
            }

            if (call.Expression is not MemberAccessExpressionSyntax member) break;
            supported &= member.Name.Identifier.ValueText switch
            {
                "ReverseMap" => call.ArgumentList.Arguments.Count == 0,
                "ForMember" => SupportedMember(context, call),
                _ => false
            };
            expression = member.Expression;
        }

        context.ReportDiagnostic(Diagnostic.Create(Diagnostics.Get(2), node.GetLocation(),
            "Replace runtime configuration with static CreateMap<TSource, TDestination>() chains in separate [ZenMapperComposition] classes"));
        return false;
    }

    private static bool SupportedMember(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax call)
    {
        var args = call.ArgumentList.Arguments;
        if (args.Count != 2 || args.Any(a => a.NameColon != null) ||
            args[0].Expression is not LambdaExpressionSyntax { Body: MemberAccessExpressionSyntax target } selector ||
            args[1].Expression is not LambdaExpressionSyntax config) return false;

        var model = context.SemanticModel;
        var token = context.CancellationToken;
        bool IsReceiver(ExpressionSyntax receiver, LambdaExpressionSyntax lambda) =>
            model.GetSymbolInfo(receiver, token).Symbol is IParameterSymbol p &&
            SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, model.GetSymbolInfo(lambda, token).Symbol);

        if (!IsReceiver(target.Expression, selector) ||
            model.GetSymbolInfo(target, token).Symbol is not IPropertySymbol property) return false;
        var options = config.Body is BlockSyntax block ? block.Statements.Cast<SyntaxNode>().ToArray() : [config.Body];
        if (options.Length == 0) return false;
        foreach (var item in options)
        {
            var expression = item is ExpressionStatementSyntax statement ? statement.Expression : item;
            if (expression is not InvocationExpressionSyntax option ||
                option.Expression is not MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } access ||
                !IsReceiver(access.Expression, config)) return false;
            var values = option.ArgumentList.Arguments;
            if (name.Identifier.ValueText == "Ignore") return options.Length == 1 && values.Count == 0;
            if (values.Count != 1 || values[0].NameColon != null) return false;
            var value = values[0].Expression;
            switch (name.Identifier.ValueText)
            {
                case "MapFrom" when value is LambdaExpressionSyntax { Body: ExpressionSyntax } lambda &&
                    model.GetSymbolInfo(lambda, token).Symbol is IMethodSymbol { Parameters.Length: 1 } &&
                    model.AnalyzeDataFlow(lambda) is { Succeeded: true, CapturedInside.IsEmpty: true }:
                    break;
                case "NullSubstitute" when model.ClassifyConversion(value, property.Type).IsImplicit &&
                    (model.GetConstantValue(value, token).HasValue ||
                     model.GetSymbolInfo(value, token).Symbol is IFieldSymbol { IsStatic: true, IsReadOnly: true }):
                    break;
                default: return false;
            }
        }
        return true;
    }
}
