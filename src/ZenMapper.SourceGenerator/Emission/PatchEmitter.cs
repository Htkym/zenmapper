using System.Linq;

namespace ZenMapper.SourceGenerator;

internal sealed partial class DirectMapEmitter
{
    public static string EmitMembers(Route route)
    {
        var map = route.Map;
        var writer = new Code(route.Owner.Namespace);
        var token = $"global::ZenMapper.MemberToken<{map.Target}>";
        writer.Open($"{route.Visibility} static class {route.Name}Members");
        for (var i = 0; i < map.Members.Length; i++)
        {
            var name = map.Members[i];
            writer.Line($"public static readonly {token} {name.Id()} = new({i}, \"{name}\");");
        }
        writer.Summary("Looks up the patch mask token for a destination member.");
        writer.Open($"public static bool TryGetMemberToken(ReadOnlySpan<char> memberName, out {token} token)");
        writer.Open("switch (memberName)");
        foreach (var name in map.Members) writer.Line($"case \"{name}\": token = {name.Id()}; return true;");
        writer.Line("default: token = default; return false;");
        writer.Close();
        writer.Close();
        writer.Summary("Looks up the name of a destination member by its mask position.");
        writer.Open("public static bool TryGetMemberName(ushort memberId, [global::System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? memberName)");
        writer.Open("memberName = memberId switch");
        for (var i = 0; i < map.Members.Length; i++) writer.Line($"{i} => \"{map.Members[i]}\",");
        writer.Line("_ => null");
        writer.Close(";");
        writer.Line("return memberName != null;");
        writer.Close();
        writer.Close();
        return writer.ToString();
    }

    private void EmitPatch(bool guarded, bool fallible = false)
    {
        var guard = guarded ? ", ref TGuard guard" : "";
        var generics = guarded ? "<TGuard>" : "";
        var constraint = guarded ? $" where TGuard : struct, global::ZenMapper.IPatchGuard<{map.Target}>" : "";
        var result = $"global::ZenMapper.PatchResult<{map.Target}>";
        var returns = fallible ? $"global::ZenMapper.MapResult<{result}>" : result;
        OpenDirectMethod(returns, fallible ? "TryPatch" : "Patch", !map.TryMap ? Code.Inline : null,
            $", {map.Target} destination{guard}", guarded ? ", destination, ref guard" : ", destination", generics, constraint);
        code.Line(DestinationGuard);
        if (map.TryMap) Preflight(fallible ? result : null);
        var updates = PrepareUpdates();
        var high = members.Any(b => b.Bit >= 64 && b.Bit < 128);
        var overflow = members.Any(b => b.Bit >= 128);
        code.Line("ulong low = 0;");
        if (high) code.Line("ulong high = 0;");
        if (overflow) code.Line("bool overflow = false;");
        if (guarded)
        {
            foreach (var b in members)
            {
                code.Line($"{Type(b)} old{b.Bit} = default!;");
                if (b.Bit >= 128) code.Line($"bool changed{b.Bit} = false;");
            }
            code.Line("bool accepted = false;");
            code.Open("try");
        }
        foreach (var b in updates) Assign(b, patch: true, guarded);
        var arguments = "low, " + (high ? "high" : "0UL") + (overflow ? ", overflow" : "");
        code.Line($"var mask = new global::ZenMapper.PatchMask<{map.Target}>({arguments});");
        if (guarded)
        {
            code.Open("if (mask.IsEmpty || guard.Accept(destination, mask))");
            code.Line("accepted = true;");
            code.Line("return new(mask);");
            code.Close();
            code.Close();
            code.Open("finally");
            code.Open("if (!accepted)");
            foreach (var b in Enumerable.Reverse(members))
            {
                var condition = b.Bit >= 128 ? $"changed{b.Bit}" : $"({Word(b)} & {Flag(b)}) != 0";
                code.Line($"if ({condition}) destination.{b.Name.Id()} = old{b.Bit};");
            }
            code.Close();
            code.Close();
            code.Line("return default;");
        }
        else code.Line(fallible ? $"return new(new {result}(mask));" : "return new(mask);");
        code.Close();
    }

    private static string Word(MemberBindingPlan b) => b.Bit < 64 ? "low" : "high";
    private static string Flag(MemberBindingPlan b) => $"(1UL << {b.Bit % 64})";

    private void CompareAndSet(MemberBindingPlan b, bool guarded)
    {
        var target = "destination." + b.Name.Id();
        var current = target;
        if (guarded)
        {
            current = $"old{b.Bit}";
            code.Line($"{current} = {target};");
        }
        var condition = b.Type switch
        {
            "string" or "int" or "bool" or "char" or "byte" or "sbyte" or "long" or "uint" or "ulong" or "short" or "ushort" or "decimal"
                => $"{current} != candidate",
            _ => $"!EqualityComparer<{Type(b)}>.Default.Equals({current}, candidate)"
        };
        code.Open($"if ({condition})");
        if (b.Bit < 128) code.Line($"{Word(b)} |= {Flag(b)};");
        else code.Line(guarded ? $"overflow = changed{b.Bit} = true;" : "overflow = true;");
        code.Line($"{target} = candidate;");
        code.Close();
    }
}
