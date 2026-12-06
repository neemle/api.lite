using Neemle.ApiLite.Tests;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape
// of materialized.pick. It is an EXACT-TEMPLATE check on the text our own generators write
// (MaterializedToolTemplates), and it fails closed. The text is read token by token (GeneratedText.Code: no
// string, comment or directive is code, and Composer's line breaks are no tokens). First gate: a text that holds a
// Malformed token, a directive besides #nullable and #pragma, or, in the catalogue or the wrapper, a verbatim
// identifier (@name) or an interpolated string, is refused whole. Then:
//   - the wrapper: the name MaterializedPickTool stands in exactly one place that is not the dispatch arm
//     `=> MaterializedPickTool(`; the tokens from the start of that declaration equal the wrapper template, so the
//     statements, their order, the one call of Pick, its receiver and its argument order cannot differ by a token; and
//     the declaration is a member of a type whose header equals the type template;
//   - the catalogue: the one member expression body `GeneratedCatalogue() => new McpToolSpec[] { ... };` of such a type
//     whose every entry is exactly `new("plain name", ...)`, holds exactly one entry named "materialized.pick", and
//     that entry equals the entry template.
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

    internal const string NotAMember = "the wrapper of materialized.pick is not a member of the expected type (it is "
        + "declared in a method's body or outside every type)";

    internal const string WrapperMismatch = "the wrapper of materialized.pick is not the expected one, token for token";

    private static readonly string[] Harmless = ["nullable", "pragma"];

    internal static List<string> Faults(string generated)
    {
        if (CodeLexer.Lex(generated).Any(t => t.Kind == CodeToken.Kinds.Malformed)) return [MalformedFault];
        if (GeneratedText.DirectiveNames(generated).Any(name => !Harmless.Contains(name))) return [DirectiveFault];
        var code = GeneratedText.Code(generated);
        return [.. CatalogueFault(code), .. WrapperFault(code)];
    }

    // A verbatim identifier or an interpolated string: forms the check does not model.
    private static bool Unmodelled(IEnumerable<CodeToken> tokens) => tokens.Any(t =>
        (t.Kind == CodeToken.Kinds.Word && t.Text.StartsWith('@'))
        || (t.Kind == CodeToken.Kinds.String && (t.Text.StartsWith('$') || t.Text.StartsWith("@$"))));

    private static List<string> CatalogueFault(List<CodeToken> code)
    {
        const string head = "GeneratedCatalogue() => new global::Neemle.ApiLite.McpToolSpec[] {";
        var at = GeneratedText.IndexOf(code, head);
        if (at < 0 || GeneratedText.IndexOf(code, head, at + 1) >= 0 || !InExpectedType(code, at)) return [NoCatalogue];
        var open = at + GeneratedText.Code(head).Count - 1;
        var close = CodeParts.Close(code, open);
        if (close < 0 || close + 1 >= code.Count || code[close + 1].Text != ";") return [NoCatalogue];
        if (Unmodelled(code.Skip(open + 1).Take(close - open - 1))) return [UnmodelledFault];
        var entries = CodeParts.Parts(code, open);
        if (!entries.All(IsNewCall)) return [EntryForm];
        var named = entries.Where(e => FirstLiteral(e) == "\"materialized.pick\"").ToList();
        if (named.Count != 1) return [EntryCount];
        return MaterializedToolTemplates.Entry.Mismatch(named[0], 0) is { } where ? [$"{EntryMismatch} ({where})"] : [];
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

    // The wrapper is named in one place, the declaration, and in the dispatch arm of the generated switch.
    private static List<string> WrapperFault(List<CodeToken> code)
    {
        var named = Enumerable.Range(0, code.Count)
            .Where(i => code[i].Text.TrimStart('@') == MaterializedToolTemplates.WrapperName).ToList();
        if (named.Any(i => code[i].Text.StartsWith('@'))) return [UnmodelledFault];
        var declared = named.Where(i => i == 0 || code[i - 1].Text != "=>").ToList();
        if (declared.Count == 0) return [NoWrapper];
        if (declared.Count > 1) return [TwoWrappers];
        var template = MaterializedToolTemplates.Wrapper;
        var start = declared[0] - template.IndexOf(MaterializedToolTemplates.WrapperName);
        if (Unmodelled(code.Skip(Math.Max(start, 0)).Take(template.Length))) return [UnmodelledFault];
        if (template.Mismatch(code, start) is { } where) return [$"{WrapperMismatch} ({where})"];
        return InExpectedType(code, start) ? [] : [NotAMember];
    }

    // Whether the declaration at `index` is a member of the expected type: the nearest brace still open before it is
    // the opening brace of a type whose header equals the type template (a method or a local function has another
    // header, whatever it carries).
    private static bool InExpectedType(List<CodeToken> code, int index)
    {
        var depth = 0;
        for (var i = index - 1; i >= 0; i--)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "}" ? 1 : code[i].Text == "{" ? -1 : 0;
            if (depth < 0) return Header(code, i);
        }

        return false;
    }

    // Whether the tokens right before the brace at `brace` are the header of the expected type.
    private static bool Header(List<CodeToken> code, int brace) =>
        MaterializedToolTemplates.Type.Mismatch(code, brace - MaterializedToolTemplates.Type.Length) is null;
}
