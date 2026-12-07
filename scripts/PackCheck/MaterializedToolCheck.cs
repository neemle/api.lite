using Neemle.ApiLite.Tests;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape
// of materialized.pick. It is an EXACT-TEMPLATE check on the text our own generators write
// (MaterializedToolTemplates), and it fails closed. The text is read token by token (GeneratedText.Code: no
// string, comment or directive is code, and Composer's line breaks are no tokens). First gate: a text that holds a
// Malformed token, a directive that is not exactly `#nullable enable|disable` or `#pragma warning disable|restore ...`,
// a backslash in code (an escaped identifier), or, in the catalogue or the wrapper, a verbatim identifier (@name) or
// an interpolated string, is refused whole. Then each part must start after `;`, `}` or `{` (a dispatch arm after
// `{` or `,`) and equal its template, whole:
//   - the catalogue member (its head up to the brace of the array), declared once (a reference to the name, `nameof`
//     or a call, declares nothing), then its entries: each exactly
//     `new("plain name", ...)`, exactly one named "materialized.pick", and that one equal to the entry template;
//   - the wrapper: the name MaterializedPickTool is declared in exactly one place, and the tokens from the start of
//     that declaration equal the wrapper template (statements, their order, both read keys, the one call of Pick, its
//     receiver and its argument order cannot differ by a token);
//   - the dispatch: exactly one arm calls the wrapper, it equals the arm template, the token after it is a comma or
//     the brace that closes the switch (nothing is chained on the arm's result), every arm before it is a plain
//     constant pattern of another tool, and the switch is the one of the method GeneratedTool, read on its parameter
//     `__name`: the member header up to `switch` equals its template;
//   - the type: the catalogue member and the wrapper are direct members, and the arm is in a switch that is a direct
//     member, of ONE type, whose header (at a boundary too) equals the type template.
// That is the shape of the generated code. That the value then reaches the host is MaterializedPeerRuntimeTests.
// SelfTest plants each kind of mutation of the real text and expects exactly one fault, its own.
internal static class MaterializedToolCheck
{
    internal const string MalformedFault = "the generated code holds a malformed token (a literal or comment that "
        + "never ends), which the check cannot read: it refuses the text";

    internal const string DirectiveFault = "the generated code holds a preprocessor directive besides #nullable and "
        + "#pragma (#if, #line, #define, ...), which the check cannot follow: it refuses the text";

    internal const string UnmodelledFault = "the catalogue, the wrapper or the name of the wrapper is spelled with a "
        + "verbatim identifier (@name) or holds an interpolated string, which the check does not read: it refuses it";

    internal const string NoCatalogue = "the generated code does not hold exactly one `GeneratedCatalogue() => new "
        + "McpToolSpec[] { ... };` member expression body of the type that holds the wrapper";

    internal const string EntryForm = "an entry of the catalogue is not exactly `new(\"plain name\", ...)`";

    internal const string EntryCount = "the catalogue does not hold exactly one entry named materialized.pick";

    internal const string EntryMismatch = "the catalogue entry of materialized.pick is not the expected one, token for "
        + "token";

    internal const string NoWrapper = "no wrapper of materialized.pick (MaterializedPickTool) is in the generated code";

    internal const string TwoWrappers = "the generated code names the wrapper of materialized.pick in more than one "
        + "place besides the dispatch arm `=> MaterializedPickTool(`";

    internal const string NotAMember = "the catalogue, the wrapper or the dispatch is not a member of the expected "
        + "type (it is in a method's body, outside every type, or the header of its type is not the expected one)";

    internal const string DifferentTypes = "the catalogue, the wrapper and the dispatch are not members of one type";

    internal const string NoDispatch = "the dispatch does not hold exactly one arm that calls the wrapper";

    internal const string DispatchMismatch = "the dispatch arm of materialized.pick is not the expected one, token for "
        + "token";

    internal const string WrapperMismatch = "the wrapper of materialized.pick is not the expected one, token for token";

    private static readonly System.Text.RegularExpressions.Regex Allowed = new(
        @"^(#nullable (enable|disable)|#pragma warning (disable|restore)( [A-Za-z0-9_]+(, ?[A-Za-z0-9_]+)*)?)$");

    internal static List<string> Faults(string generated)
    {
        if (Gate(generated) is { } gated) return [gated];
        var code = GeneratedText.Code(generated);
        int catalogue = -1, wrapper = -1, arm = -1;
        var fault = CatalogueFault(code, out catalogue) ?? WrapperFault(code, out wrapper)
            ?? ArmFault(code, out arm) ?? TypeFault(code, catalogue, wrapper, arm);
        return fault is null ? [] : [fault];
    }

    // The faults of the three checks that read the text each on its own, in no order: the catalogue, the wrapper and
    // the dispatch (the check of the type reads what they found). A planted text is refused for ITS fault when exactly
    // one of them reports; the self-test asks for it. Null when a gate refuses the text before they read it.
    internal static List<string>? Independent(string generated)
    {
        if (Gate(generated) is not null) return null;
        var code = GeneratedText.Code(generated);
        var faults = new[] { CatalogueFault(code, out _), WrapperFault(code, out _), ArmFault(code, out _) };
        return [.. faults.OfType<string>()];
    }

    // The fault of the whole text before any part is read: a malformed token, a directive, a backslash in code.
    private static string? Gate(string generated)
    {
        if (CodeLexer.Lex(generated).Any(t => t.Kind == CodeToken.Kinds.Malformed)) return MalformedFault;
        if (GeneratedText.Directives(generated).Any(d => !Allowed.IsMatch(d))) return DirectiveFault;
        var backslash = GeneratedText.Code(generated).Any(t => t.Kind == CodeToken.Kinds.Punct && t.Text == "\\");
        return backslash ? UnmodelledFault : null;
    }

    // A verbatim identifier or an interpolated string: forms the check does not model.
    private static bool Unmodelled(IEnumerable<CodeToken> tokens) => tokens.Any(t =>
        (t.Kind == CodeToken.Kinds.Word && t.Text.StartsWith('@'))
        || (t.Kind == CodeToken.Kinds.String && (t.Text.StartsWith('$') || t.Text.StartsWith("@$"))));

    // Whether the token before `start` ends or opens a member.
    private static bool AtBoundary(List<CodeToken> code, int start) =>
        start > 0 && code[start - 1].Text is ";" or "}" or "{";

    // Every place the word stands in the code (a verbatim spelling counts), in one linear pass.
    private static List<int> Places(List<CodeToken> code, string word) =>
        [.. Enumerable.Range(0, code.Count).Where(i => code[i].Text.TrimStart('@') == word)];

    private static string? CatalogueFault(List<CodeToken> code, out int brace)
    {
        brace = -1;
        var template = MaterializedToolTemplates.CatalogueHead;
        var declared = GeneratedText.DeclaredNames(code);
        var places = Places(code, MaterializedToolTemplates.CatalogueName).Where(declared.Contains).ToList();
        if (places.Count != 1) return NoCatalogue;
        var start = places[0] - template.IndexOf(MaterializedToolTemplates.CatalogueName);
        if (!AtBoundary(code, start) || template.Mismatch(code, start) is not null) return NoCatalogue;
        brace = Enclosing(code, start);
        return EntriesFault(code, start + template.Length - 1);
    }

    // The fault of the entries of the catalogue whose list opens at `open`; null when the one entry is the expected
    // one.
    private static string? EntriesFault(List<CodeToken> code, int open)
    {
        var close = CodeParts.Close(code, open);
        if (close < 0 || close + 1 >= code.Count || code[close + 1].Text != ";") return NoCatalogue;
        if (Unmodelled(code.Skip(open + 1).Take(close - open - 1))) return UnmodelledFault;
        var entries = CodeParts.Parts(code, open);
        if (!entries.All(IsNewCall)) return EntryForm;
        var named = entries.Where(e => FirstLiteral(e) == "\"materialized.pick\"").ToList();
        if (named.Count != 1) return EntryCount;
        var entry = MaterializedToolTemplates.Entry.Mismatch(named[0], 0);
        return entry is null ? null : $"{EntryMismatch} ({entry})";
    }

    // Exactly one `new(` call and nothing around it, whose first argument is a plain string literal.
    private static bool IsNewCall(List<CodeToken> part) =>
        part.Count >= 3 && part[0].Text == "new" && part[1].Text == "(" && CodeParts.Close(part, 1) == part.Count - 1
        && FirstLiteral(part) is not null;

    // The first argument of the new(...) call when it is one plain string literal.
    private static string? FirstLiteral(List<CodeToken> call)
    {
        var first = CodeParts.Parts(call, 1) is [{ Count: 1 } one, ..] ? one[0] : default;
        return ExactTemplate.IsPlainString(first) ? first.Text : null;
    }

    // The wrapper is named in one place besides the dispatch arm: its declaration.
    private static string? WrapperFault(List<CodeToken> code, out int brace)
    {
        brace = -1;
        var named = Places(code, MaterializedToolTemplates.WrapperName);
        if (named.Any(i => code[i].Text.StartsWith('@'))) return UnmodelledFault;
        var declared = named.Where(i => i == 0 || code[i - 1].Text != "=>").ToList();
        if (declared.Count == 0) return NoWrapper;
        if (declared.Count > 1) return TwoWrappers;
        var template = MaterializedToolTemplates.Wrapper;
        var start = declared[0] - template.IndexOf(MaterializedToolTemplates.WrapperName);
        if (Unmodelled(code.Skip(Math.Max(start, 0)).Take(template.Length))) return UnmodelledFault;
        if (!AtBoundary(code, start))
            return $"{WrapperMismatch} (the declaration stands after `{code[Math.Max(start - 1, 0)].Text}`, not after "
                + "`;`, `}` or `{`)";
        brace = Enclosing(code, start);
        return template.Mismatch(code, start) is { } where ? $"{WrapperMismatch} ({where})" : null;
    }

    // Exactly one arm of the dispatch calls the wrapper, and it is the expected arm; its switch is in the type.
    private static string? ArmFault(List<CodeToken> code, out int brace)
    {
        brace = -1;
        var arms = Places(code, MaterializedToolTemplates.WrapperName)
            .Where(i => i > 0 && code[i - 1].Text == "=>").ToList();
        if (arms.Count != 1) return NoDispatch;
        var template = MaterializedToolTemplates.Arm;
        var start = arms[0] - template.IndexOf(MaterializedToolTemplates.WrapperName);
        var before = start > 0 ? code[start - 1].Text : "";
        if (before is not ("{" or ",")) return $"{DispatchMismatch} (the arm stands after `{before}`)";
        var open = Enclosing(code, start);
        brace = Enclosing(code, open);
        if (template.Mismatch(code, start) is { } where) return $"{DispatchMismatch} ({where})";
        return SwitchFault(code, open) ?? ShadowFault(code, open, start) ?? ArmEnd(code, start + template.Length);
    }

    // The arms of the switch before the arm of the wrapper are plain constant patterns of other tools (`"name" =>`):
    // another kind of arm (a guard, a `var` or type pattern, the same name) could take the request first.
    private static string? ShadowFault(List<CodeToken> code, int open, int start)
    {
        var shadow = CodeParts.Split(code, open + 1, start).FirstOrDefault(arm => !IsOtherToolArm(arm));
        if (shadow is null) return null;
        var first = shadow.Count == 0 ? "nothing" : $"`{shadow[0].Text}`";
        return $"{DispatchMismatch} (an arm before it starts {first}, not `\"name\" =>` of another tool)";
    }

    private static bool IsOtherToolArm(List<CodeToken> arm) =>
        arm.Count > 2 && ExactTemplate.IsPlainString(arm[0]) && arm[1].Text == "=>"
        && arm[0].Text != MaterializedToolTemplates.ToolLiteral;

    // The switch whose brace is at `open` is the one of the dispatch method: its member header, whole, stands after a
    // boundary (the name of the method and the value the switch reads are part of it).
    private static string? SwitchFault(List<CodeToken> code, int open)
    {
        var head = MaterializedToolTemplates.DispatchHead;
        var start = open - head.Length;
        if (!AtBoundary(code, start))
            return $"{DispatchMismatch} (the member that holds the switch does not stand after `;`, `}}` or `{{`)";
        return head.Mismatch(code, start) is { } where ? $"{DispatchMismatch} (the switch: {where})" : null;
    }

    // The arm ends where it should: before a comma, or before the brace that closes the switch. A token after it that
    // goes on with the arm (a call chained on its result) is a different arm.
    private static string? ArmEnd(List<CodeToken> code, int end)
    {
        var after = end < code.Count ? code[end].Text : "the end of the text";
        return after is "," or "}"
            ? null
            : $"{DispatchMismatch} (the arm is followed by `{after}`, not by `,` or `}}`)";
    }

    // The three parts are direct members of a type with the expected header, and of the same one.
    private static string? TypeFault(List<CodeToken> code, int catalogue, int wrapper, int arm)
    {
        var braces = new[] { catalogue, wrapper, arm };
        if (!braces.All(b => Header(code, b))) return NotAMember;
        return braces.Distinct().Count() == 1 ? null : DifferentTypes;
    }

    // The nearest brace still open before `index`, -1 when there is none.
    private static int Enclosing(List<CodeToken> code, int index)
    {
        var depth = 0;
        for (var i = index - 1; i >= 0; i--)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "}" ? 1 : code[i].Text == "{" ? -1 : 0;
            if (depth < 0) return i;
        }

        return -1;
    }

    // Whether the tokens right before the brace at `brace` are the header of the expected type, after a boundary.
    private static bool Header(List<CodeToken> code, int brace)
    {
        var start = brace - MaterializedToolTemplates.Type.Length;
        return brace >= 0 && AtBoundary(code, start) && MaterializedToolTemplates.Type.Mismatch(code, start) is null;
    }
}
