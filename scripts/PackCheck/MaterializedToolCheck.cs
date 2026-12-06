using Neemle.ApiLite.Tests;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape of
// materialized.pick. The check reads the CODE of the text token by token (GeneratedText.Code: no string, comment or
// directive is code, and Composer's line breaks are no tokens), so a commented-out line, text in a string and a method
// that exists only in a comment prove nothing. A text with conditional compilation is refused whole: which of its
// branches is on cannot be read from tokens. It proves, in the text the generators wrote:
//   - the catalogue, the one expression body `GeneratedCatalogue() => new McpToolSpec[] { ... };`, holds exactly one
//     entry named "materialized.pick", and that entry's argument list is exactly an McpToolArgumentSpec[] initializer
//     (nothing is called on it) with the entry of "added" exactly once;
//   - the wrapper of the tool is one block-bodied method of a type (not a local function, not expression-bodied, not
//     declared twice), whose body reads the argument by name into a local at its top level and calls Pick once, with
//     the shape's constructor, and nothing else, as the only argument, the local as the constructor's second argument,
//     and that name appears nowhere else in the body: no write (any assignment operator, ++, --, out, ref) and no
//     second declaration or use can stand between the read and the call.
// That is the shape of the generated code. That the value then reaches the host is MaterializedPeerRuntimeTests.
// SelfTest plants each way the check could be satisfied by something else, and expects exactly one fault, its own.
internal static class MaterializedToolCheck
{
    internal const string ConditionalFault = "the generated code holds conditional compilation (#if), which the check "
        + "cannot follow: it refuses the text";

    internal const string NoCatalogue = "the generated code does not hold exactly one `GeneratedCatalogue() => new "
        + "McpToolSpec[] { ... };` expression body";

    internal const string EntryCount = "the catalogue does not hold exactly one entry named materialized.pick";

    internal const string ArgumentMissing = "the catalogue entry of materialized.pick does not list the argument added "
        + "exactly once in an McpToolArgumentSpec[] initializer that is its whole argument list";

    internal const string NoWrapper = "no wrapper of materialized.pick (Task<string> MaterializedPickTool) is in the "
        + "generated code";

    internal const string TwoWrappers = "the generated code declares the wrapper of materialized.pick more than once";

    internal const string NotAMember = "the wrapper of materialized.pick is not a member of a type (it is declared in "
        + "another method's body)";

    internal const string NoBlockBody = "the wrapper of materialized.pick has no block body";

    internal const string NoRead = "the wrapper does not read the argument added into a local at the top level of its "
        + "body";

    internal const string NotHanded = "the wrapper does not call Pick with the shape's constructor and the read local "
        + "as its second argument";

    internal const string NotConstructor = "the argument of Pick is not exactly the shape's constructor expression, or "
        + "Pick is called more than once";

    internal const string Reassigned = "the read local is written to after the read (assignment, ++, --, out or ref)";

    internal const string LocalReused = "the name of the read local appears in the wrapper besides its declaration and "
        + "the constructor argument";

    private const string Spec = "new(\"added\", \"string\", false, null, false, null)";

    private const string Declaration = "Task<string> MaterializedPickTool(";

    private const string ReadCall = "global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");";

    private const string Shape = "new global::PackConsumer.Materialized.MaterializedToolShape(";

    internal static List<string> Faults(string generated)
    {
        if (GeneratedText.HasConditionalCompilation(generated)) return [ConditionalFault];
        var code = GeneratedText.Code(generated);
        return [.. CatalogueFault(code), .. WrapperFault(code)];
    }

    private static List<string> CatalogueFault(List<CodeToken> code)
    {
        const string head = "GeneratedCatalogue() => new global::Neemle.ApiLite.McpToolSpec[] {";
        var at = GeneratedText.IndexOf(code, head);
        if (at < 0 || GeneratedText.IndexOf(code, head, at + 1) >= 0) return [NoCatalogue];
        var open = at + GeneratedText.Code(head).Count - 1;
        var close = CodeParts.Close(code, open);
        if (close < 0 || close + 1 >= code.Count || code[close + 1].Text != ";") return [NoCatalogue];
        var named = CodeParts.Parts(code, open).Where(IsNamedPick).ToList();
        if (named.Count != 1) return [EntryCount];
        return ListsArgumentOnce(named[0]) ? [] : [ArgumentMissing];
    }

    // new("materialized.pick", ...): the first argument of a new expression is the literal.
    private static bool IsNamedPick(List<CodeToken> entry)
    {
        if (entry.Count < 3 || entry[0].Text != "new" || entry[1].Text != "(") return false;
        var arguments = CodeParts.Parts(entry, 1);
        return arguments.Count >= 1 && arguments[0].Count == 1 && arguments[0][0].Text == "\"materialized.pick\"";
    }

    // new("materialized.pick", <description>, new global::...McpToolArgumentSpec[] { ..., Spec, ... }, ...) with the
    // initializer as the whole third argument.
    private static bool ListsArgumentOnce(List<CodeToken> entry)
    {
        var arguments = CodeParts.Parts(entry, 1);
        if (arguments.Count < 3) return false;
        const string head = "new global::Neemle.ApiLite.McpToolArgumentSpec[] {";
        var list = arguments[2];
        if (GeneratedText.IndexOf(list, head) != 0) return false;
        var open = GeneratedText.Code(head).Count - 1;
        if (CodeParts.Close(list, open) != list.Count - 1) return false;
        var wanted = GeneratedText.Code(Spec).Select(t => t.Text).ToArray();
        return CodeParts.Parts(list, open).Count(s => s.Select(t => t.Text).SequenceEqual(wanted)) == 1;
    }

    private static List<string> WrapperFault(List<CodeToken> code)
    {
        var declaration = GeneratedText.IndexOf(code, Declaration);
        if (declaration < 0) return [NoWrapper];
        if (GeneratedText.IndexOf(code, Declaration, declaration + 1) >= 0) return [TwoWrappers];
        if (!EnclosedByType(code, declaration)) return [NotAMember];
        var end = CodeParts.Close(code, declaration + GeneratedText.Code(Declaration).Count - 1);
        if (end < 0 || end + 1 >= code.Count || code[end + 1].Text != "{") return [NoBlockBody];
        return BodyFault(GeneratedText.BodyAfter(code, end)) is { } fault ? [fault] : [];
    }

    // Whether the declaration at `index` is a member of a type, or stands at the top of the text: the nearest brace
    // still open before it is the brace of a type, not the body of a method.
    private static bool EnclosedByType(List<CodeToken> code, int index)
    {
        var depth = 0;
        for (var i = index - 1; i >= 0; i--)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "}" ? 1 : code[i].Text == "{" ? -1 : 0;
            if (depth < 0) return OpensType(code, i);
        }

        return true;
    }

    // Whether the header of the brace at `brace` is a type's: a class, struct, record or interface keyword comes before
    // any token that ends a member or opens a parameter list.
    private static bool OpensType(List<CodeToken> code, int brace)
    {
        for (var i = brace - 1; i >= 0; i--)
        {
            var text = code[i].Text;
            if (code[i].Kind == CodeToken.Kinds.Punct && text is ";" or "}" or "{" or ")" or "=>") return false;
            var word = code[i].Kind == CodeToken.Kinds.Word;
            if (word && text is "class" or "struct" or "record" or "interface") return true;
        }

        return false;
    }

    // var __kN = global::Neemle.ApiLite.McpArgs.Str(__a, "added"); ... .Pick(new ...MaterializedToolShape(__bN, __kN))
    private static string? BodyFault(List<CodeToken> body)
    {
        var read = GeneratedText.IndexOf(body, ReadCall);
        if (read < 3 || body[read - 1].Text != "=" || body[read - 3].Text != "var" || Depth(body, read) != 0)
            return NoRead;
        var local = body[read - 2].Text;
        var pick = GeneratedText.IndexOf(body, ".Pick(", read);
        if (pick < 0) return NotHanded;
        if (GeneratedText.IndexOf(body, ".Pick(", pick + 1) >= 0) return NotConstructor;
        var arguments = CodeParts.Parts(body, pick + 2);
        if (arguments.Count != 1 || !IsConstruction(arguments[0])) return NotConstructor;
        var constructor = CodeParts.Parts(arguments[0], GeneratedText.Code(Shape).Count - 1);
        if (constructor.Count != 2 || constructor[1].Count != 1 || constructor[1][0].Text != local) return NotHanded;
        if (Reassigns(body.Skip(read + 1).ToList(), local)) return Reassigned;
        return body.Count(t => t.Kind == CodeToken.Kinds.Word && t.Text == local) == 2 ? null : LocalReused;
    }

    // The brackets of the tokens before `index` that are still open.
    private static int Depth(List<CodeToken> tokens, int index)
    {
        var depth = 0;
        foreach (var token in tokens.Take(index).Where(t => t.Kind == CodeToken.Kinds.Punct))
            depth += token.Text is "(" or "[" or "{" or "?[" ? 1 : token.Text is ")" or "]" or "}" ? -1 : 0;
        return depth;
    }

    // The shape's constructor call and nothing around it: the tokens start with `new ...Shape(` and its closing
    // parenthesis is the last token.
    private static bool IsConstruction(List<CodeToken> part) =>
        GeneratedText.IndexOf(part, Shape) == 0
        && CodeParts.Close(part, GeneratedText.Code(Shape).Count - 1) == part.Count - 1;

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
