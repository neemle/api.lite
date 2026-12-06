using Neemle.ApiLite.Tests;

namespace PackCheck;

// CONSUMER H (APIL-60): what the generated MCP text must say about the argument a peer added to the body shape of
// materialized.pick. It is a SHAPE check on the text our own generators write, and it fails closed: the text is read
// token by token (GeneratedText.Code: no string, comment or directive is code, and Composer's line breaks are no
// tokens), and a text that holds a Malformed token, a directive besides #nullable and #pragma, or, inside the catalogue
// or the wrapper, a verbatim identifier (@name) or an interpolated string, is refused whole, because the check does not
// model what those can do. The forms it does model are few: every catalogue entry and every argument is exactly
// `new("plain name", ...)`; a form that is not that is refused, not read. It proves, in the text the generators wrote:
//   - the catalogue, the one member expression body `GeneratedCatalogue() => new McpToolSpec[] { ... };` of a type,
//     holds exactly one entry named "materialized.pick", and that entry's argument list is exactly an
//     McpToolArgumentSpec[] initializer (nothing is called on it) with exactly one argument named "added", whose
//     specification is the one expected;
//   - the wrapper of the tool (declared as Task<string> MaterializedPickTool, once, a block-bodied member of a type)
//     reads the argument by name into a local at its top level, calls Pick exactly once, as a top-level statement (not
//     in a lambda, a local function or a block, not by conditional access, not before the read), with the shape's
//     constructor, and nothing else, as the only argument, the local as the constructor's second argument, and that
//     name appears nowhere else in the body: no write (any assignment operator, ++, --, out, ref), deconstruction,
//     second declaration or other use can stand between the read and the call.
// That is the shape of the generated code. That the value then reaches the host is MaterializedPeerRuntimeTests.
// SelfTest plants each way the check could be satisfied by something else, and expects exactly one fault, its own.
internal static class MaterializedToolCheck
{
    internal const string MalformedFault = "the generated code holds a malformed token (a literal or comment that "
        + "never ends), which the check cannot read: it refuses the text";

    internal const string DirectiveFault = "the generated code holds a preprocessor directive besides #nullable and "
        + "#pragma (#if, #line, #define, ...), which the check cannot follow: it refuses the text";

    internal const string UnmodelledFault = "the catalogue or the wrapper holds a verbatim identifier (@name) or an "
        + "interpolated string, which the check does not read: it refuses it";

    internal const string NoCatalogue = "the generated code does not hold exactly one `GeneratedCatalogue() => new "
        + "McpToolSpec[] { ... };` member expression body of a type";

    internal const string EntryForm = "an entry of the catalogue is not exactly `new(\"plain name\", ...)`";

    internal const string EntryCount = "the catalogue does not hold exactly one entry named materialized.pick";

    internal const string ArgumentMissing = "the catalogue entry of materialized.pick does not list the argument added "
        + "exactly once, as `new(\"added\", ...)` with the expected specification, in an McpToolArgumentSpec[] "
        + "initializer that is its whole argument list";

    internal const string NoWrapper = "no wrapper of materialized.pick (Task<string> MaterializedPickTool) is in the "
        + "generated code";

    internal const string TwoWrappers = "the generated code declares the wrapper of materialized.pick more than once";

    internal const string NotAMember = "the wrapper of materialized.pick is not a member of a type (it is declared in "
        + "another method's body or outside every type)";

    internal const string NoBlockBody = "the wrapper of materialized.pick has no block body";

    internal const string NoRead = "the wrapper does not read the argument added into a local at the top level of its "
        + "body";

    internal const string NotHanded = "the wrapper does not call Pick, after the read, with the shape's constructor "
        + "and the read local as its second argument";

    internal const string NotConstructor = "the argument of Pick is not exactly the shape's constructor expression, or "
        + "Pick is named more than once";

    internal const string PickNested = "the Pick call is not a top-level statement of the wrapper (it is in a block, a "
        + "lambda or a local function, or called by conditional access)";

    internal const string Reassigned = "the read local is written to after the read (assignment, ++, --, out or ref)";

    internal const string LocalReused = "the name of the read local appears in the wrapper besides its declaration and "
        + "the constructor argument";

    private const string Spec = "new(\"added\", \"string\", false, null, false, null)";

    private const string ReadCall = "global::Neemle.ApiLite.McpArgs.Str(__a, \"added\");";

    private const string Shape = "new global::PackConsumer.Materialized.MaterializedToolShape(";

    private static readonly string[] Harmless = ["nullable", "pragma"];

    internal static List<string> Faults(string generated)
    {
        var tokens = CodeLexer.Lex(generated);
        if (tokens.Any(t => t.Kind == CodeToken.Kinds.Malformed)) return [MalformedFault];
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
        if (at < 0 || GeneratedText.IndexOf(code, head, at + 1) >= 0 || !EnclosedByType(code, at)) return [NoCatalogue];
        var open = at + GeneratedText.Code(head).Count - 1;
        var close = CodeParts.Close(code, open);
        if (close < 0 || close + 1 >= code.Count || code[close + 1].Text != ";") return [NoCatalogue];
        if (Unmodelled(code.Skip(open + 1).Take(close - open - 1))) return [UnmodelledFault];
        var entries = CodeParts.Parts(code, open);
        if (!entries.All(IsNewCall)) return [EntryForm];
        var named = entries.Where(e => FirstLiteral(e) == "\"materialized.pick\"").ToList();
        if (named.Count != 1) return [EntryCount];
        return ListsArgumentOnce(named[0]) ? [] : [ArgumentMissing];
    }

    // Exactly one `new(` call and nothing around it, whose first argument is a plain string literal.
    private static bool IsNewCall(List<CodeToken> part) =>
        part.Count >= 3 && part[0].Text == "new" && part[1].Text == "(" && CodeParts.Close(part, 1) == part.Count - 1
        && FirstLiteral(part) is not null;

    // The first argument of the new(...) call when it is one regular string literal with no escape in it.
    private static string? FirstLiteral(List<CodeToken> call)
    {
        var first = CodeParts.Parts(call, 1) is [{ Count: 1 } one, ..] ? one[0] : default;
        var regular = first.Kind == CodeToken.Kinds.String && first.Text.StartsWith('"')
            && !first.Text.StartsWith("\"\"\"");
        var plain = regular && !first.Text.Contains('\\');
        return plain ? first.Text : null;
    }

    // new("materialized.pick", <description>, new global::...McpToolArgumentSpec[] { ... }, ...) with the initializer
    // as the whole third argument, each element of it a new(...) call, exactly one of them named "added", and that one
    // exactly the expected specification.
    private static bool ListsArgumentOnce(List<CodeToken> entry)
    {
        var arguments = CodeParts.Parts(entry, 1);
        const string head = "new global::Neemle.ApiLite.McpToolArgumentSpec[] {";
        if (arguments.Count < 3 || GeneratedText.IndexOf(arguments[2], head) != 0) return false;
        var open = GeneratedText.Code(head).Count - 1;
        if (CodeParts.Close(arguments[2], open) != arguments[2].Count - 1) return false;
        var elements = CodeParts.Parts(arguments[2], open);
        if (!elements.All(IsNewCall)) return false;
        var added = elements.Where(e => FirstLiteral(e) == "\"added\"").ToList();
        var wanted = GeneratedText.Code(Spec).Select(t => t.Text);
        return added.Count == 1 && added[0].Select(t => t.Text).SequenceEqual(wanted);
    }

    // The wrapper is declared by name, once, wherever it is and whatever it returns; what is declared must be
    // `Task<string> MaterializedPickTool(...)`, a member of a type, with a block body.
    private static List<string> WrapperFault(List<CodeToken> code)
    {
        var declared = Declarations(code);
        if (declared.Count == 0) return [NoWrapper];
        if (declared.Count > 1) return [TwoWrappers];
        var at = declared[0];
        if (GeneratedText.IndexOf(code, "Task<string>", Math.Max(at - 4, 0)) != at - 4) return [NoWrapper];
        if (!EnclosedByType(code, at)) return [NotAMember];
        var end = CodeParts.Close(code, at + 1);
        if (code[end + 1].Text != "{") return [NoBlockBody];
        var body = GeneratedText.BodyAfter(code, end);
        if (Unmodelled(body)) return [UnmodelledFault];
        return BodyFault(body) is { } fault ? [fault] : [];
    }

    // The index of every word MaterializedPickTool that is followed by a parameter list and then a body, block or
    // expression: a declaration. A call is followed by something else.
    private static List<int> Declarations(List<CodeToken> code)
    {
        var found = new List<int>();
        for (var i = 4; i + 1 < code.Count; i++)
        {
            if (code[i].Text != "MaterializedPickTool" || code[i + 1].Text != "(") continue;
            var close = CodeParts.Close(code, i + 1);
            if (close >= 0 && close + 1 < code.Count && code[close + 1].Text is "{" or "=>") found.Add(i);
        }

        return found;
    }

    // Whether the declaration at `index` is a member of a type: the nearest brace still open before it is the brace of
    // a type, not the body of a method. Text outside every type has no such brace.
    private static bool EnclosedByType(List<CodeToken> code, int index)
    {
        var depth = 0;
        for (var i = index - 1; i >= 0; i--)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "}" ? 1 : code[i].Text == "{" ? -1 : 0;
            if (depth < 0) return OpensType(code, i);
        }

        return false;
    }

    // Whether the header of the brace at `brace` is a type's: a class, struct, record or interface keyword comes before
    // any token that ends a member (a parameter list or a primary constructor does not).
    private static bool OpensType(List<CodeToken> code, int brace)
    {
        for (var i = brace - 1; i >= 0; i--)
        {
            var text = code[i].Text;
            if (code[i].Kind == CodeToken.Kinds.Punct && text is ";" or "}" or "{") return false;
            if (code[i].Kind == CodeToken.Kinds.Word && text is "class" or "struct" or "record" or "interface")
                return true;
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
        var picks = Enumerable.Range(0, body.Count).Where(i => body[i].Text == "Pick").ToList();
        if (picks.Count == 0 || picks[0] < read) return NotHanded;
        if (picks.Count > 1) return NotConstructor;
        if (!IsTopLevelCall(body, picks[0])) return PickNested;
        var arguments = CodeParts.Parts(body, picks[0] + 1);
        if (arguments.Count != 1 || !IsConstruction(arguments[0])) return NotConstructor;
        var constructor = CodeParts.Parts(arguments[0], GeneratedText.Code(Shape).Count - 1);
        if (constructor.Count != 2 || constructor[1].Count != 1 || constructor[1][0].Text != local) return NotHanded;
        if (Reassigns(body.Skip(read + 1).ToList(), local)) return Reassigned;
        return body.Count(t => t.Kind == CodeToken.Kinds.Word && t.Text == local) == 2 ? null : LocalReused;
    }

    // Whether the word Pick at `pick` is `.Pick(` in a statement of the top level of the body: no bracket open, and
    // no lambda or anonymous method in the statement before it (a local function with a block body has a bracket
    // open, one with an expression body has a lambda arrow).
    private static bool IsTopLevelCall(List<CodeToken> body, int pick)
    {
        if (body[pick - 1].Text != "." || pick + 1 >= body.Count || body[pick + 1].Text != "(") return false;
        var depth = 0;
        var statement = 0;
        for (var i = 0; i < pick; i++)
        {
            if (body[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += body[i].Text is "(" or "[" or "{" or "?[" ? 1 : body[i].Text is ")" or "]" or "}" ? -1 : 0;
            if (depth == 0 && body[i].Text is ";" or "}") statement = i + 1;
        }

        return depth == 0
            && !body.Skip(statement).Take(pick - statement).Any(t => t.Text is "=>" or "delegate");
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
    // is stepped by ++ or --, or is handed on as an out or ref argument. A deconstruction target is no write this
    // sees, and it is a second use of the name, which BodyFault refuses.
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
