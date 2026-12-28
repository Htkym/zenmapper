using Microsoft.CodeAnalysis;

namespace ZenMapper.SourceGenerator;

internal static class Diagnostics
{
    private static readonly DiagnosticDescriptor Rule1 = new DiagnosticDescriptor("ZMAP0001", "Unmapped destination member", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule2 = new DiagnosticDescriptor("ZMAP0002", "Unsupported profile statement", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule3 = new DiagnosticDescriptor("ZMAP0003", "No compatible mapping", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule4 = new DiagnosticDescriptor("ZMAP0004", "Nullable source", "{0}", "ZenMapper", DiagnosticSeverity.Warning, true);
    private static readonly DiagnosticDescriptor Rule5 = new DiagnosticDescriptor("ZMAP0005", "Irreversible mapping", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule6 = new DiagnosticDescriptor("ZMAP0006", "Recursive mapping", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule7 = new DiagnosticDescriptor("ZMAP0007", "Incompatible projection", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule8 = new DiagnosticDescriptor("ZMAP0008", "Unsupported update", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule9 = new DiagnosticDescriptor("ZMAP0009", "Duplicate mapping", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule10 = new DiagnosticDescriptor("ZMAP0010", "Patch without optional fields", "{0}", "ZenMapper", DiagnosticSeverity.Warning, true);
    private static readonly DiagnosticDescriptor Rule11 = new DiagnosticDescriptor("ZMAP0011", "Sensitive source member", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule12 = new DiagnosticDescriptor("ZMAP0012", "Explicit member required", "{0}", "ZenMapper", DiagnosticSeverity.Error, true);
    private static readonly DiagnosticDescriptor Rule13 = new DiagnosticDescriptor("ZMAP0013", "Migrate AutoMapper profile", "{0}", "ZenMapper", DiagnosticSeverity.Info, true);
    private static readonly DiagnosticDescriptor Rule14 = new DiagnosticDescriptor("ZMAP0014", "Prefer a typed map", "{0}", "ZenMapper", DiagnosticSeverity.Info, true);

    private static readonly DiagnosticDescriptor[] Rules = [Rule1, Rule2, Rule3, Rule4, Rule5, Rule6, Rule7, Rule8, Rule9, Rule10, Rule11, Rule12, Rule13, Rule14];
    public static DiagnosticDescriptor Get(int id) => Rules[id - 1];
}
