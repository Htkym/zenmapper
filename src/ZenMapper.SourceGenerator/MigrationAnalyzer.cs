using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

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
        var steps = new Stack<(InvocationExpressionSyntax Call, IMethodSymbol Method)>();
        while (expression is InvocationExpressionSyntax call)
        {
            var method = context.SemanticModel.GetSymbolInfo(call, context.CancellationToken).Symbol as IMethodSymbol;
            if (method?.Name == "CreateMap" && SymbolEqualityComparer.Default.Equals(method.ContainingType, profile))
            {
                if (method.Arity != 2) break;
                supported &= call.ArgumentList.Arguments.Count == 0 && call.Expression is GenericNameSyntax &&
                    method.TypeArguments.All(t => t is INamedTypeSymbol { IsRefLikeType: false } && CanName(t) && Accessible(context, t)) &&
                    SupportedSteps(context, steps);
                return true;
            }

            if (call.Expression is not MemberAccessExpressionSyntax member) break;
            if (method == null || method.IsExtensionMethod || method.ContainingType.Space() != "AutoMapper" ||
                call.ArgumentList.Arguments.Any(a => a.NameColon != null))
                supported = false;
            else steps.Push((call, method));
            expression = member.Expression;
        }

        context.ReportDiagnostic(Diagnostic.Create(Diagnostics.Get(2), node.GetLocation(),
            "Replace runtime configuration with static CreateMap<TSource, TDestination>() chains in separate [ZenMapperComposition] classes"));
        return false;
    }

    private static bool SupportedSteps(SyntaxNodeAnalysisContext context,
        Stack<(InvocationExpressionSyntax Call, IMethodSymbol Method)> steps)
    {
        var seen = new HashSet<string>();
        var bindings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var reverse = false;
        foreach (var (call, method) in steps)
        {
            var args = call.ArgumentList.Arguments;
            if (method.Name == "ReverseMap")
            {
                if (reverse || args.Count != 0) return false;
                reverse = true;
                seen.Clear();
                bindings.Clear();
                continue;
            }
            if (method.Name is "ForMember" or "ForCtorParam")
            {
                if (!SupportedMember(context, call, method, bindings)) return false;
                continue;
            }
            if (reverse && (method.Name != "ConstructUsing" ||
                context.Compilation.GetTypeByMetadataName("ZenMapper.ReverseMapExpression`2")?.GetMembers(method.Name).Length != 1))
                return false;
            if (method.Name != "Include" && !seen.Add(method.Name)) return false;
            var valid = method.Name switch
            {
                "Include" or "IncludeBase" => method.Arity == 2 && args.Count == 0 && method.TypeArguments.All(t => Accessible(context, t)),
                "BeforeMap" or "AfterMap" => args.Count == 1 &&
                    SupportedLambda(context, args[0].Expression, method, hook: true),
                "ConstructUsing" or "ConvertUsing" => (method.Name != "ConvertUsing" || steps.Count == 1) &&
                    args.Count == 1 && SupportedLambda(context, args[0].Expression, method),
                _ => false
            };
            if (!valid) return false;
        }
        return true;
    }

    private static bool Accessible(SyntaxNodeAnalysisContext context, ISymbol symbol) =>
        symbol is not INamedTypeSymbol { IsFileLocal: true } &&
        context.Compilation.IsSymbolAccessibleWithin(symbol, context.Compilation.Assembly);

    private static bool SupportedLambda(SyntaxNodeAnalysisContext context, ExpressionSyntax expression,
        IMethodSymbol method, bool hook = false)
    {
        var model = context.SemanticModel;
        return expression is LambdaExpressionSyntax lambda && lambda.AsyncKeyword.IsKind(SyntaxKind.None) &&
            (lambda.Body is ExpressionSyntax || hook && !lambda.Body.DescendantNodes().OfType<ReturnStatementSyntax>().Any()) &&
            model.GetSymbolInfo(lambda, context.CancellationToken).Symbol is IMethodSymbol signature &&
            signature.Parameters.Length == (hook ? 2 : 1) &&
            SymbolEqualityComparer.Default.Equals(signature.Parameters[0].Type, method.ContainingType.TypeArguments.FirstOrDefault()) &&
            model.AnalyzeDataFlow(lambda) is { Succeeded: true, CapturedInside.IsEmpty: true } &&
            lambda.Body.DescendantNodesAndSelf().OfType<ExpressionSyntax>()
                .Where(n => n is SimpleNameSyntax or BaseObjectCreationExpressionSyntax or ElementAccessExpressionSyntax)
                .All(CanUse);

        bool CanUse(ExpressionSyntax expression)
        {
            var symbol = model.GetSymbolInfo(expression, context.CancellationToken).Symbol;
            if (symbol == null || symbol.DeclaredAccessibility == Accessibility.NotApplicable) return true;
            if (!Accessible(context, symbol)) return false;
            if (symbol is not IPropertySymbol property) return true;
            var access = expression.Parent is MemberAccessExpressionSyntax member && member.Name == expression ? member : expression;
            var operation = model.GetOperation(access, context.CancellationToken);
            while (operation?.Parent is ITupleOperation or IParenthesizedOperation) operation = operation.Parent;
            if (operation?.Parent is IAssignmentOperation assignment && assignment.Target == operation)
            {
                if (property.SetMethod == null || !Accessible(context, property.SetMethod)) return false;
                if (assignment is ISimpleAssignmentOperation or IDeconstructionAssignmentOperation) return true;
            }
            if (operation?.Parent is IIncrementOrDecrementOperation &&
                (property.SetMethod == null || !Accessible(context, property.SetMethod))) return false;
            return property.GetMethod != null && Accessible(context, property.GetMethod);
        }
    }

    private static bool SupportedMember(SyntaxNodeAnalysisContext context, InvocationExpressionSyntax call,
        IMethodSymbol method, HashSet<string> bindings)
    {
        var args = call.ArgumentList.Arguments;
        if (args.Count != 2 || args[1].Expression is not LambdaExpressionSyntax config ||
            !config.AsyncKeyword.IsKind(SyntaxKind.None)) return false;

        var model = context.SemanticModel;
        var token = context.CancellationToken;
        bool IsReceiver(ExpressionSyntax receiver, LambdaExpressionSyntax lambda) =>
            model.GetSymbolInfo(receiver, token).Symbol is IParameterSymbol p &&
            SymbolEqualityComparer.Default.Equals(p.ContainingSymbol, model.GetSymbolInfo(lambda, token).Symbol);

        IPropertySymbol? property = null;
        string? parameter = null;
        if (method.Name == "ForCtorParam")
        {
            if (model.GetConstantValue(args[0].Expression, token) is not { Value: string name } ||
                !bindings.Add(name)) return false;
            parameter = name;
        }
        else
        {
            if (args[0].Expression is not LambdaExpressionSyntax { Body: MemberAccessExpressionSyntax target } selector ||
                target.Expression is not IdentifierNameSyntax || !IsReceiver(target.Expression, selector) ||
                model.GetSymbolInfo(target, token).Symbol is not IPropertySymbol { DeclaredAccessibility: Accessibility.Public } p ||
                !bindings.Add(p.Name)) return false;
            property = p;
        }
        var options = config.Body is BlockSyntax block ? block.Statements.Cast<SyntaxNode>().ToArray() : [config.Body];
        if (options.Length == 0) return false;
        var seen = new HashSet<string>();
        foreach (var item in options)
        {
            var expression = item is ExpressionStatementSyntax statement ? statement.Expression : item;
            if (expression is not InvocationExpressionSyntax option ||
                option.Expression is not MemberAccessExpressionSyntax { Name: IdentifierNameSyntax name } access ||
                !IsReceiver(access.Expression, config) || !seen.Add(name.Identifier.ValueText) ||
                model.GetSymbolInfo(option, token).Symbol is not IMethodSymbol { IsExtensionMethod: false } ||
                property == null && name.Identifier.ValueText != "MapFrom") return false;
            var values = option.ArgumentList.Arguments;
            if (name.Identifier.ValueText == "Ignore") return options.Length == 1 && values.Count == 0;
            if (values.Count != 1 || values[0].NameColon != null) return false;
            var value = values[0].Expression;
            switch (name.Identifier.ValueText)
            {
                case "MapFrom" when value is LambdaExpressionSyntax { Body: ExpressionSyntax from } &&
                    SupportedLambda(context, value, method):
                    if (parameter != null && (method.ContainingType.TypeArguments[1] is not INamedTypeSymbol destination ||
                        !destination.InstanceConstructors.Any(c => c.DeclaredAccessibility == Accessibility.Public &&
                            c.Parameters.Any(p => string.Equals(p.Name, parameter, StringComparison.OrdinalIgnoreCase) &&
                                model.ClassifyConversion(from, p.Type).IsImplicit))))
                        return false;
                    break;
                case "PreCondition" or "Condition" when property is
                    { IsRequired: false, SetMethod: { IsInitOnly: false, DeclaredAccessibility: Accessibility.Public } } &&
                    SupportedLambda(context, value, method):
                    break;
                case "NullSubstitute" when property != null && model.ClassifyConversion(value, property.Type).IsImplicit &&
                    (model.GetConstantValue(value, token).HasValue ||
                     model.GetSymbolInfo(value, token).Symbol is IFieldSymbol { IsStatic: true, IsReadOnly: true } field &&
                     Accessible(context, field)):
                    break;
                default: return false;
            }
        }
        return true;
    }
}
