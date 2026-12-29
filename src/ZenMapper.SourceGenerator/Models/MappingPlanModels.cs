using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace ZenMapper.SourceGenerator;

internal sealed record Site(string Path, int Start, int Length)
{
    public static Site Of(SyntaxNode node) => new(node.SyntaxTree.FilePath, node.SpanStart, node.Span.Length);
}

internal sealed record Issue(int Number, Site Site, string Message, string? Member = null, bool MissingTryMap = false)
{
    public Diagnostic Create(SyntaxTree tree) => Diagnostic.Create(Diagnostics.Get(Number),
        Location.Create(tree, new TextSpan(Site.Start, Site.Length)),
        MissingTryMap ? ImmutableDictionary<string, string?>.Empty.Add("Enable", "EnableTryMap") :
        Member == null ? null : ImmutableDictionary<string, string?>.Empty.Add("Member", Member), Message);
}

internal sealed record Pair(string Source, string Target);

internal sealed record ProfilePlan(string Namespace, string Name, bool Public, EquatableArray<string> Imports,
    EquatableArray<TypeMapPlanModel> Maps, EquatableArray<Issue> Issues)
{
    public string FullName => "global::" + (Namespace == "" ? "" : Namespace + ".") + Name;
}

internal sealed record CompositionPlanModel(string Namespace, string Name, bool Public, EquatableArray<string> Profiles, Site Site);

internal sealed record TypeMapPlanModel(
    Site Site, Pair Pair, string SourceName, string TargetName, bool ValueSource,
    bool Public, bool Abstract, bool CanUpdate, bool Patch, bool TryMap, bool Projection, bool Deep, bool Strict,
    string? Construct, string? Convert, string? Converter, string? TryConverter,
    string? Before, string? After, Pair? Base, EquatableArray<Pair> Includes,
    EquatableArray<string> Members, EquatableArray<MemberBindingPlan> Bindings, MappingStrategy Strategy, bool Synthetic = false,
    EnumConversion? Enum = null)
{
    public string Source => Pair.Source;
    public string Target => Pair.Target;
}

internal enum MappingStrategy { Standard, MemberInitializer, Positional, Bitwise }

internal enum BindingKind
{
    Direct, Flattened, Custom, Ignored, Resolver, Nested, Array, List, Enumerable, EnumerableToArray, Dictionary, CopyCollection, Parse, Numeric, Enum, Missing
}

internal sealed record ConditionalAccess(string Receiver, string Member);

internal sealed record RegisteredBinding(Pair Pair, BindingKind Kind);

internal sealed record EnumConversion(string Target, string? Arms)
{
    public string Apply(string expression, bool nullable = false)
    {
        if (Arms == null) return $"({Target}{(nullable ? "?" : "")})({expression})";
        var empty = nullable ? $"null => ({Target}?)null, " : "";
        return $"(({expression}) switch {{ {Arms}{empty}_ => throw new global::System.ArgumentOutOfRangeException(nameof(source)) }})";
    }
}

internal sealed record MemberBindingPlan(
    int Bit, string Name, string Type, string Underlying, bool Nullable, bool ValueType, bool Writable,
    bool InitOnly, bool Required, int Argument, bool Explicit, BindingKind Kind, string Expression,
    string Projection, string? Precondition = null, string? Condition = null, string? Fallback = null,
    string? PatchType = null, string? Service = null, Pair? Nested = null, bool SourceNullable = false,
    string? Parse = null, string? ErrorCode = null, bool Sensitive = false, ConditionalAccess? Access = null,
    bool StablePatch = false, EnumConversion? Enum = null, RegisteredBinding? Registered = null);

internal sealed record Candidate(ProfilePlan? Profile, CompositionPlanModel? Composition, EquatableArray<Issue> Issues);

internal sealed record OutputFile(string Name, string Text);
internal sealed record Output(EquatableArray<OutputFile> Files, EquatableArray<Issue> Issues);
