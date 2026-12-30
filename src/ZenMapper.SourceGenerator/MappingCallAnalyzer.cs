using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace ZenMapper.SourceGenerator;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class MappingCallAnalyzer : DiagnosticAnalyzer
{
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Diagnostics.Get(3), Diagnostics.Get(7), Diagnostics.Get(8)];

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var contract = start.Compilation.GetTypeByMetadataName("ZenMapper.IMapper");
            if (contract == null) return;
            var registered = new Lazy<INamedTypeSymbol[]>(() => Compositions(start.Compilation.Assembly.GlobalNamespace, contract).ToArray());
            start.RegisterOperationAction(ctx =>
            {
                var call = (IInvocationOperation)ctx.Operation;
                var method = call.TargetMethod;
                if (method.Arity != 2 || method.Name is not ("Map" or "MapInto" or "Patch" or "TryMap" or "ProjectTo") ||
                    method.TypeArguments.Any(t => t is ITypeParameterSymbol || t.TypeKind == TypeKind.Error)) return;
                var owner = method.ContainingType;
                var types = SymbolEqualityComparer.Default.Equals(owner, contract) ? registered.Value :
                    IsGenerated(owner, contract) ? new[] { owner } : Array.Empty<INamedTypeSymbol>();
                if (types.Length == 0) return;
                var expected = method.Name switch
                {
                    "MapInto" when method.Parameters[0].RefKind == RefKind.None => "ITypedBufferMapper",
                    "MapInto" => "ITypedUpdater",
                    "Patch" => "ITypedPatcher",
                    "TryMap" => "ITypedFallibleMapper",
                    "ProjectTo" => "ITypedProjector",
                    _ => "ITypedMapper"
                };
                bool Supports(INamedTypeSymbol type, string name) => type.Interfaces.Any(i =>
                    i.Name == name && i.Arity == 2 && i.Space() == "ZenMapper" &&
                    SymbolEqualityComparer.Default.Equals(i.TypeArguments[0], method.TypeArguments[0]) &&
                    SymbolEqualityComparer.Default.Equals(i.TypeArguments[1], method.TypeArguments[1]));
                if (types.Any(t => Supports(t, expected))) return;
                var id = expected is "ITypedUpdater" or "ITypedPatcher" ? 8 : expected == "ITypedProjector" ? 7 : 3;
                var option = method.Name switch
                {
                    "ProjectTo" => "EnableProjection",
                    "Patch" => "EnablePatch",
                    "TryMap" => "EnableTryMap",
                    _ => null
                };
                ImmutableDictionary<string, string?>? properties = null;
                if (option != null)
                {
                    var candidates = types.Where(t => Supports(t, "ITypedMapper")).Take(2).ToArray();
                    if (candidates.Length == 1 && SymbolEqualityComparer.Default.Equals(candidates[0].ContainingAssembly, ctx.Compilation.Assembly) &&
                        (method.Name != "Patch" || Supports(candidates[0], "ITypedUpdater")) &&
                        ctx.Compilation.GetTypeByMetadataName($"ZenMapper.{expected}`2") is { } route)
                        properties = ImmutableDictionary<string, string?>.Empty.Add("Enable", option)
                            .Add("Mapper", candidates[0].ToDisplayString())
                            .Add("Route", route.Construct(method.TypeArguments.ToArray()).Full());
                }
                ctx.ReportDiagnostic(Diagnostic.Create(Diagnostics.Get(id), call.Syntax.GetLocation(), properties,
                    $"No {method.Name} route from '{method.TypeArguments[0]}' to '{method.TypeArguments[1]}' in the selected composition."));
            }, OperationKind.Invocation);
        });
    }

    private static bool IsGenerated(INamedTypeSymbol type, INamedTypeSymbol mapper) =>
        type.Interfaces.Contains(mapper, SymbolEqualityComparer.Default) && type.Interfaces.Any(i => i.Name == "ITypedMapper" && i.Space() == "ZenMapper");

    private static IEnumerable<INamedTypeSymbol> Compositions(INamespaceSymbol ns, INamedTypeSymbol mapper)
    {
        foreach (var type in ns.GetTypeMembers()) if (IsGenerated(type, mapper)) yield return type;
        foreach (var child in ns.GetNamespaceMembers())
            foreach (var type in Compositions(child, mapper)) yield return type;
    }
}
