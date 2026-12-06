using Neemle.ApiLite.Tests;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape of
// materialized.pick. The check reads the CODE of the text token by token (GeneratedText.Code: no string, comment or
// directive is code, and Composer's line breaks are no tokens), so a commented-out line, text in a string and a method
// that exists only in a comment prove nothing. It proves, in the text the generators wrote:
//   - the catalogue (the McpToolSpec[] initializer) has an entry whose name is "materialized.pick" and whose argument
//     list (an McpToolArgumentSpec[] initializer, at its own level, not nested) has the entry of "added";
//   - the wrapper method of the tool (found by its declaration, ending at its own closing brace) reads the argument by
//     name into a local and hands that same local, unchanged, as the second argument of the shape's constructor.
// That is the shape of the generated code. That the value then reaches the host is MaterializedPeerRuntimeTests.
// SelfTest plants each way the check could be satisfied by something else.
internal static class MaterializedToolCheck
{
    internal const string CatalogueFault = "the catalogue entry of materialized.pick does not list the argument added";

    internal const string WrapperFault = "the wrapper of materialized.pick does not read the argument added and hand "
        + "that value to the shape's two-argument constructor";

    internal const string NoWrapper = "no wrapper of materialized.pick (Task<string> MaterializedPickTool) is in the "
        + "generated code";

    private const string Spec = "new(\"added\", \"string\", false, null, false, null)";

    internal static List<string> Faults(string generated)
    {
        var code = GeneratedText.Code(generated);
        var faults = new List<string>();
        if (!CatalogueListsAdded(code)) faults.Add(CatalogueFault);
        var wrapper = GeneratedText.IndexOf(code, "Task<string> MaterializedPickTool(");
        if (wrapper < 0) faults.Add(NoWrapper);
        else if (!WrapperHandsOnTheValue(GeneratedText.BodyAfter(code, wrapper))) faults.Add(WrapperFault);
        return faults;
    }

    static bool CatalogueListsAdded(List<CodeToken> code)
    {
        const string head = "new global::Neemle.ApiLite.McpToolSpec[] {";
        var at = GeneratedText.IndexOf(code, head);
        if (at < 0) return false;
        var entries = CodeParts.Parts(code, at + GeneratedText.Code(head).Count - 1);
        return entries.Any(IsEntryWithTheArgument);
    }

    // new("materialized.pick", <description>, new global::Neemle.ApiLite.McpToolArgumentSpec[] { ..., Spec, ... }, ...)
    static bool IsEntryWithTheArgument(List<CodeToken> entry)
    {
        if (entry.Count < 3 || entry[0].Text != "new" || entry[1].Text != "(") return false;
        var arguments = CodeParts.Parts(entry, 1);
        var named = arguments.Count >= 3 && arguments[0].Count == 1 && arguments[0][0].Text == "\"materialized.pick\"";
        if (!named) return false;
        const string head = "new global::Neemle.ApiLite.McpToolArgumentSpec[] {";
        if (GeneratedText.IndexOf(arguments[2], head) != 0) return false;
        var specs = CodeParts.Parts(arguments[2], GeneratedText.Code(head).Count - 1);
        var wanted = GeneratedText.Code(Spec).Select(t => t.Text).ToArray();
        return specs.Any(s => s.Select(t => t.Text).SequenceEqual(wanted));
    }

    // var __kN = global::Neemle.ApiLite.McpArgs.Str(__a, "added"); ... .Pick(new ...MaterializedToolShape(__bN, __kN))
    static bool WrapperHandsOnTheValue(List<CodeToken> body)
    {
        var read = GeneratedText.IndexOf(body, "global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");");
        if (read < 3 || body[read - 1].Text != "=" || body[read - 3].Text != "var") return false;
        var local = body[read - 2].Text;
        const string head = ".Pick(new global::PackConsumer.Materialized.MaterializedToolShape(";
        var hand = GeneratedText.IndexOf(body, head, read);
        if (hand < 0) return false;
        var arguments = CodeParts.Parts(body, hand + GeneratedText.Code(head).Count - 1);
        var between = body.Skip(read + 1).Take(hand - read - 1).ToList();
        return arguments.Count == 2 && arguments[1].Count == 1 && arguments[1][0].Text == local
            && !Reassigns(between, local);
    }

    private static readonly HashSet<string> Assignments =
        ["=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", ">>>=", "??="];

    // Whether the tokens write to the local: it is the target of any assignment operator (compound and ??= included),
    // is stepped by ++ or --, or is handed on as an out or ref argument.
    private static bool Reassigns(List<CodeToken> tokens, string local)
    {
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Text != local) continue;
            var before = i > 0 ? tokens[i - 1].Text : "";
            var after = i + 1 < tokens.Count ? tokens[i + 1].Text : "";
            if (before is "out" or "ref" or "++" or "--" || after is "++" or "--" || Assignments.Contains(after))
                return true;
        }

        return false;
    }
}
