using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ZenMapper.SourceGenerator;

internal sealed partial class ProfileSyntaxParser(SemanticModel model)
{
    private readonly Queue<(INamedTypeSymbol Type, Site Site)> clones = [];
    private readonly List<Issue> issues = [];
    private readonly List<TypeMapPlanModel> maps = [];

    public static Candidate? Read(GeneratorSyntaxContext context, System.Threading.CancellationToken cancellation)
    {
        var syntax = (ClassDeclarationSyntax)context.Node;
        var symbol = context.SemanticModel.GetDeclaredSymbol(syntax, cancellation);
        if (symbol == null || symbol.IsAbstract) return null;
        var isProfile = false;
        for (var parent = symbol.BaseType; parent != null; parent = parent.BaseType)
            if (parent.Full() == "global::ZenMapper.Profile") isProfile = true;
        var configs = symbol.GetAttributes().Where(a => a.AttributeClass?.Full() == "global::ZenMapper.ZenMapperCompositionAttribute").ToArray();
        if (!isProfile && configs.Length == 0) return null;
        if (symbol.DeclaringSyntaxReferences.First(r => r.GetSyntax(cancellation) is ClassDeclarationSyntax c &&
            (c.BaseList != null || c.AttributeLists.Count > 0)).GetSyntax(cancellation) != syntax) return null;
        var site = Site.Of(syntax);
        if (symbol.ContainingType != null || symbol.Arity != 0 || syntax.Modifiers.Any(SyntaxKind.FileKeyword))
            return new(null, null, new Issue[] { new(2, site, "Use a non-generic, top-level profile or composition.") });
        if (configs.Length > 0)
        {
            if (!syntax.Modifiers.Any(SyntaxKind.PartialKeyword))
                return new(null, null, new Issue[] { new(2, site, "Declare the composition as partial.") });
            var profiles = configs.SelectMany(a => a.ConstructorArguments).Where(a => a.Kind == TypedConstantKind.Array && !a.IsNull)
                .SelectMany(a => a.Values).Select(v => v.Value).OfType<ITypeSymbol>().Select(Symbols.Full).ToArray();
            return new(null, new(symbol.Space(), symbol.Name, symbol.Visible(), profiles, site), default);
        }
        var parser = new ProfileSyntaxParser(context.SemanticModel);
        var constructors = symbol.InstanceConstructors.Where(c => !c.IsImplicitlyDeclared).ToArray();
        if (constructors.Length != 1 || constructors[0].DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax(cancellation) is not ConstructorDeclarationSyntax ctor ||
            ctor.Initializer != null)
            return new(null, null, new Issue[] { new(2, site, "Use a single profile constructor with static mapping statements.") });
        if (ctor.SyntaxTree != syntax.SyntaxTree) parser = new(context.SemanticModel.Compilation.GetSemanticModel(ctor.SyntaxTree));
        if (ctor.Body != null)
        {
            foreach (var statement in ctor.Body.Statements)
            {
                cancellation.ThrowIfCancellationRequested();
                if (statement is ExpressionStatementSyntax expr) parser.Parse(expr.Expression);
                else parser.issues.Add(new(2, Site.Of(statement), "Only unconditional CreateMap chains are supported."));
            }
        }
        else if (ctor.ExpressionBody != null) parser.Parse(ctor.ExpressionBody.Expression);
        else parser.issues.Add(new(2, site, "The profile constructor must have a body."));
        while (parser.clones.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var (type, origin) = parser.clones.Dequeue();
            var key = new Pair(type.Full(), type.Full());
            if (parser.maps.Any(m => m.Pair == key)) continue;
            try
            {
                parser.maps.Add(parser.Bind(new(type, type, origin) { Clone = true }, origin, null) with { Synthetic = true });
            }
            catch (Unsupported ex)
            {
                parser.issues.Add(new(2, origin, ex.Message));
            }
        }
        var imports = ctor.Ancestors().SelectMany(n => n switch
        {
            CompilationUnitSyntax u => u.Usings.AsEnumerable(),
            BaseNamespaceDeclarationSyntax ns => ns.Usings.AsEnumerable(),
            _ => Enumerable.Empty<UsingDirectiveSyntax>()
        }).Where(u => u.GlobalKeyword.IsKind(SyntaxKind.None)).Select(u => u.WithoutTrivia().ToString()).Distinct().ToArray();
        return new(new(symbol.Space(), symbol.Name, symbol.Visible(), imports, parser.maps.ToArray(), parser.issues.ToArray()), null, default);
    }

    private sealed class Rule
    {
        public LambdaExpressionSyntax? From;
        public string? Precondition, Condition, Substitute, Resolver, Error;
        public bool Ignore, Parse;
    }

    private sealed class Definition(INamedTypeSymbol source, INamedTypeSymbol target, Site site)
    {
        public readonly INamedTypeSymbol Source = source, Target = target;
        public readonly Site Site = site;
        public readonly Dictionary<string, Rule> Members = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Rule> Parameters = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<Pair> Includes = [];
        public Pair? Base;
        public IMethodSymbol? FactoryConstructor;
        public bool Patch, Try, Projection, Clone, Strict, Reverse;
        public string? Construct, Convert, Converter, TryConverter, Before, After;
    }

    private IMethodSymbol Method(InvocationExpressionSyntax call) => model.GetSymbolInfo(call).Symbol as IMethodSymbol
        ?? throw new Unsupported($"Cannot bind '{call.Expression}' to the profile DSL.");

    private static LambdaExpressionSyntax Lambda(ExpressionSyntax expr) =>
        expr as LambdaExpressionSyntax ?? throw new Unsupported("Use an inline lambda.");

    private static ExpressionSyntax Arg(InvocationExpressionSyntax call, int index = 0) =>
        call.ArgumentList.Arguments.Count > index ? call.ArgumentList.Arguments[index].Expression :
            throw new Unsupported("Missing profile argument.");

    private void Parse(ExpressionSyntax expr)
    {
        var site = Site.Of(expr);
        var chain = new Stack<InvocationExpressionSyntax>();
        var current = expr;
        while (current is InvocationExpressionSyntax call)
        {
            chain.Push(call);
            if (call.Expression is not MemberAccessExpressionSyntax ma) break;
            current = ma.Expression;
        }
        static bool Projects(InvocationExpressionSyntax c) => c.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "EnableProjection" };
        var reverse = chain.FirstOrDefault(c => c.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ReverseMap" });
        bool projecting = chain.TakeWhile(c => c != reverse).Any(Projects);
        try
        {
            if (chain.Count == 0) throw new Unsupported("Expected CreateMap<TSource, TDestination>().");
            var root = chain.Pop();
            var create = Method(root);
            if (create.Name != "CreateMap" || create.ContainingType.Full() != "global::ZenMapper.Profile" ||
                create.TypeArguments[0] is not INamedTypeSymbol src || create.TypeArguments[1] is not INamedTypeSymbol dst ||
                src.IsRefLikeType || dst.IsRefLikeType)
                throw new Unsupported("Use CreateMap with concrete source and destination types.");
            var d = new Definition(src, dst, site);
            TypeMapPlanModel? forward = null;
            var seen = new HashSet<string>();
            foreach (var step in chain)
            {
                var method = Method(step);
                if (method.ContainingType.Space() != "ZenMapper" || method.ContainingType.Name is not ("MapExpression" or "ReverseMapExpression"))
                    throw new Unsupported("Only ZenMapper configuration calls can follow CreateMap.");
                if (method.Name != "ForMember" && method.Name != "ForCtorParam" && method.Name != "Include" &&
                    !seen.Add(method.Name)) throw new Unsupported($"Duplicate option '{method.Name}'.");
                var types = method.TypeArguments;
                string Body() => LambdaParameterRewriter.Rewrite(model, Lambda(Arg(step)));
                switch (method.Name)
                {
                    case "ForMember":
                        var selector = Lambda(Arg(step));
                        if (selector.Body is not MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax parameter } member ||
                            !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(parameter).Symbol, ((IMethodSymbol?)model.GetSymbolInfo(selector).Symbol)?.Parameters[0]))
                            throw new Unsupported("Select one destination property directly.");
                        AddRule(d.Members, member.Name.Identifier.ValueText, step, projecting);
                        break;
                    case "ForCtorParam":
                        if (model.GetConstantValue(Arg(step)) is not { HasValue: true, Value: string name }) throw new Unsupported("Use a constant constructor parameter name.");
                        AddRule(d.Parameters, name, step, projecting);
                        break;
                    case "ConstructUsing":
                        var factoryBody = Lambda(Arg(step)).Body;
                        if (factoryBody is BlockSyntax) throw new Unsupported("Use a constructor expression.");
                        if (factoryBody is BaseObjectCreationExpressionSyntax { Initializer: null, ArgumentList.Arguments.Count: 0 } creation &&
                            model.GetSymbolInfo(creation).Symbol is IMethodSymbol { Parameters.Length: 0 } factory &&
                            SymbolEqualityComparer.Default.Equals(factory.ContainingType, d.Target))
                            d.FactoryConstructor = factory;
                        d.Construct = Body();
                        break;
                    case "ConvertUsing":
                        if (types.Length != 0) d.Converter = types[0].Full();
                        else
                        {
                            if (projecting)
                            {
                                if (Lambda(Arg(step)).Body is not ExpressionSyntax expression) throw new Unsupported("Use a projection expression.");
                                CheckProjection(expression, d.Target.Name);
                                if (expression.DescendantNodesAndSelf().OfType<ConditionalAccessExpressionSyntax>().Any())
                                    throw new Unsupported("Use MapFrom for conditional access in a projection.");
                            }
                            d.Convert = Body();
                        }
                        break;
                    case "TryConvertUsing": d.TryConverter = types[0].Full(); d.Try = true; break;
                    case "Include": d.Includes.Add(new(types[0].Full(), types[1].Full())); break;
                    case "IncludeBase": d.Base = new(types[0].Full(), types[1].Full()); break;
                    case "BeforeMap": d.Before = Body(); break;
                    case "AfterMap": d.After = Body(); break;
                    case "WithReferenceHandling":
                        if (model.GetConstantValue(Arg(step)) is not { HasValue: true, Value: byte mode } || mode > 1)
                            throw new Unsupported("Use a constant reference handling mode.");
                        d.Clone = mode == 1;
                        break;
                    case "CloneReferences": d.Clone = true; break;
                    case "StrictExplicitMembers": d.Strict = true; break;
                    case "EnablePatch": d.Patch = true; break;
                    case "EnableTryMap": d.Try = true; break;
                    case "EnableProjection": d.Projection = true; break;
                    case "ReverseMap":
                        forward = Bind(d, Site.Of(((MemberAccessExpressionSyntax)step.Expression).Expression), null);
                        maps.Add(forward);
                        seen.Clear();
                        projecting = chain.SkipWhile(c => c != reverse).Any(Projects);
                        d = new(dst, src, site) { Reverse = true };
                        break;
                    default: throw new Unsupported($"Unsupported configuration '{method.Name}'.");
                }
            }
            maps.Add(Bind(d, site, forward));
        }
        catch (Unsupported ex)
        {
            issues.Add(new(projecting ? 7 : 2, ex.MissingTryMap ?? site, ex.Message,
                MissingTryMap: !projecting && ex.MissingTryMap != null));
        }
    }

    private void AddRule(Dictionary<string, Rule> rules, string name, InvocationExpressionSyntax call, bool projection)
    {
        var config = Lambda(Arg(call, 1));
        if (rules.ContainsKey(name)) throw new Unsupported($"Duplicate binding for '{name}'.");
        var rule = rules[name] = new();
        var actions = config.Body is BlockSyntax block ? block.Statements.Cast<SyntaxNode>().ToArray() : [config.Body];
        if (actions.Length == 0) throw new Unsupported("Specify a member option.");
        var seen = new HashSet<string>();
        foreach (var action in actions)
        {
            if ((action is ExpressionStatementSyntax st ? st.Expression : action) is not InvocationExpressionSyntax op ||
                op.Expression is not MemberAccessExpressionSyntax access ||
                !SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(access.Expression).Symbol, ((IMethodSymbol?)model.GetSymbolInfo(config).Symbol)?.Parameters[0]))
                throw new Unsupported("Only inline member options are supported.");
            var method = Method(op);
            if (!seen.Add(method.Name)) throw new Unsupported($"Duplicate option for '{name}'.");
            switch (method.Name)
            {
                case "Ignore": rule.Ignore = true; break;
                case "MapFrom" when op.ArgumentList.Arguments.Count == 0: rule.Resolver = method.TypeArguments[0].Full(); break;
                case "MapFrom":
                case "TryParseFrom":
                    if (rule.From != null) throw new Unsupported("Specify only one source expression.");
                    rule.From = Lambda(Arg(op));
                    if (rule.From.Body is BlockSyntax) throw new Unsupported("Use an expression lambda for MapFrom.");
                    if (method.Name == "TryParseFrom")
                    {
                        rule.Parse = true;
                        if (op.ArgumentList.Arguments.Count > 1)
                        {
                            var code = model.GetConstantValue(Arg(op, 1));
                            if (!code.HasValue) throw new Unsupported("Use a constant error code.");
                            rule.Error = code.Value as string;
                        }
                    }
                    break;
                case "Condition":
                case "PreCondition":
                    var condition = Lambda(Arg(op));
                    if (condition.Body is BlockSyntax || projection && ((IMethodSymbol)model.GetSymbolInfo(condition).Symbol!).Parameters.Length != 1)
                        throw new Unsupported("The condition cannot be projected.");
                    var rewritten = LambdaParameterRewriter.Rewrite(model, condition);
                    if (method.Name == "Condition") rule.Condition = rewritten;
                    else rule.Precondition = rewritten;
                    break;
                case "NullSubstitute":
                    var constant = model.GetConstantValue(Arg(op));
                    if (constant is { HasValue: true, Value: not null } && model.GetTypeInfo(Arg(op)).Type is { TypeKind: TypeKind.Enum } type)
                        rule.Substitute = $"({type.Full()}){SymbolDisplay.FormatPrimitive(constant.Value, true, false)}";
                    else if (constant.HasValue) rule.Substitute = constant.Value == null ? "null" : SymbolDisplay.FormatPrimitive(constant.Value, true, false);
                    else if (model.GetSymbolInfo(Arg(op)).Symbol is IFieldSymbol { IsStatic: true, IsReadOnly: true } f)
                        rule.Substitute = f.ContainingType.Full() + "." + f.Name.Id();
                    else throw new Unsupported("Use a constant or static readonly fallback.");
                    break;
                default: throw new Unsupported($"Unsupported member option '{method.Name}'.");
            }
        }
        if (rule.Ignore && actions.Length > 1 || rule.Resolver != null && rule.From != null)
            throw new Unsupported($"Conflicting rules for '{name}'.");
    }
}
