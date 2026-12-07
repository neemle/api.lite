using System.Text;

namespace Neemle.ApiLite.Tests;

// The generated C# is laid out by Neemle.CSharpComposer, which since 0.7.1 breaks the arguments of a call over lines
// once it passes 120 columns and drops redundant parentheses. A test that looks for a statement by its text compares
// the two texts through Compact, which leaves the tokens alone and removes the layout around punctuation, so the
// comparison is about the code and not about where a line was broken.
//
// Compact reads the text with CodeLexer. A string (regular, verbatim, interpolated and raw, with every hole and every
// string nested in a hole), a char literal, a comment and a preprocessor line is one token and is carried through byte
// for byte; an unterminated literal or block comment is carried through to the end. White space between two tokens is
// removed only next to ( ) , ; { } [ ] . < > : ? and only when the two tokens still read as two (so + +, - -, ? ?, > >,
// and a number before a point keep their space); anywhere else a run of white space is one space.
internal static class GeneratedText
{
    private static readonly HashSet<string> Layout = ["(", ")", ",", ";", "{", "}", "[", "]", ".", "<", ">", ":", "?"];

    internal static string Compact(string text) => Render(CodeLexer.Lex(text));

    // The tokens of the code in the text, with no white space, comment or directive between them. `>>` and `>>>` are
    // read as single `>` tokens: they close two or three generic lists as readily as they shift, and a generic type is
    // laid out either way (`A<B<C>>`, `A<B<C> >`), so both layouts must read the same. Nothing here reads a shift.
    internal static List<CodeToken> Code(string text) =>
        [.. CodeLexer.Lex(text).Where(t => t.IsCode).SelectMany(Brackets)];

    private static IEnumerable<CodeToken> Brackets(CodeToken token) =>
        token is { Kind: CodeToken.Kinds.Punct, Text: ">>" or ">>>" }
            ? token.Text.Select(_ => token with { Text = ">" })
            : [token];

    // The code tokens of the body of the first method DECLARED with a name that starts with the prefix: the name, a
    // parameter list and a brace (a call, whose list ends in ; , or ), is not a declaration). The body runs to the
    // brace that closes it; a brace in a string or a comment is no brace. With `exact` the name is the whole name,
    // not a prefix. Empty when there is none.
    internal static List<CodeToken> Method(string text, string namePrefix, bool exact = false) =>
        Declared(text, namePrefix, exact).Body;

    // The parameter list and the body of that method, both empty when there is none.
    internal static (List<CodeToken> Parameters, List<CodeToken> Body) Declared(
        string text, string namePrefix, bool exact = false) =>
        Declarations(text, namePrefix, exact).DefaultIfEmpty(([], [])).First();

    // The parameter list and the body of every method declared with that name (overloads), in the order of the text.
    internal static IEnumerable<(List<CodeToken> Parameters, List<CodeToken> Body)> Declarations(
        string text, string namePrefix, bool exact = false)
    {
        var code = Code(text);
        for (var i = 0; i + 1 < code.Count; i++)
        {
            var name = code[i].Text;
            var named = exact ? name == namePrefix : name.StartsWith(namePrefix, StringComparison.Ordinal);
            if (code[i].Kind != CodeToken.Kinds.Word || !named) continue;
            var open = ParameterOpen(code, i + 1);
            var end = open < 0 ? -1 : ListEnd(code, open);
            if (end > 0 && code[end].Text == "{")
                yield return ([.. code.Skip(open + 1).Take(end - open - 2)], BodyFrom(code, end));
        }
    }

    // Whether the name at `nameAt` declares a method or a local function (a parameter list, then a body in braces or
    // `=>`) and is not a call.
    internal static bool IsDeclaration(IReadOnlyList<CodeToken> code, int nameAt)
    {
        var open = nameAt + 1 < code.Count ? ParameterOpen(code, nameAt + 1) : -1;
        var end = open < 0 ? -1 : ListEnd(code, open);
        return end > 0 && code[end].Text is "{" or "=>";
    }

    // The index of the parenthesis that opens the parameter list of a method whose name stands just before `at`: the
    // token at `at` itself, or the one after the generic parameter list that starts there; -1 when there is none.
    private static int ParameterOpen(IReadOnlyList<CodeToken> code, int at)
    {
        var open = code[at].Text == "<" ? GenericEnd(code, at) : at;
        return open >= 0 && open < code.Count && code[open].Text == "(" ? open : -1;
    }

    private static readonly HashSet<string> NotGeneric = [";", "{", "}", "(", ")"];

    // The index of the token after the `>` that closes the generic list opened at `open`; -1 when the text goes on to a
    // token that no generic list holds, or never closes.
    private static int GenericEnd(IReadOnlyList<CodeToken> code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Count; i++)
        {
            var text = code[i].Text;
            if (text == "<") depth++;
            else if (text == ">") depth--;
            else if (NotGeneric.Contains(text)) return -1;
            if (depth <= 0) return i + 1;
        }

        return -1;
    }

    // The index of the token after the parenthesis that closes the one at `open`; -1 when it never closes.
    private static int ListEnd(IReadOnlyList<CodeToken> code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Count; i++)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "(" ? 1 : code[i].Text == ")" ? -1 : 0;
            if (depth == 0) return i + 1 < code.Count ? i + 1 : -1;
        }

        return -1;
    }

    // How many times the needle stands in the text with one of the followers as the next code token after it. A match
    // that goes on (`.ContinueWith(...)` chained onto an awaited call) is the same text with another expression on its
    // end, and is not counted; the layout between the needle and the follower is not looked at.
    internal static int CountBefore(string text, string needle, params string[] followers)
    {
        var n = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            var next = Code(text[(i + needle.Length)..]).FirstOrDefault();
            if (followers.Contains(next.Text)) n++;
        }

        return n;
    }

    // Every preprocessor directive of the text as written, without its line end and the blank around it, in order.
    internal static List<string> Directives(string text) =>
        [.. CodeLexer.Lex(text).Where(t => t.Kind == CodeToken.Kinds.Directive).Select(t => t.Text.Trim())];

    // The name of every preprocessor directive of the text (if, elif, else, endif, nullable, pragma, ...), in order.
    internal static List<string> DirectiveNames(string text) =>
        [.. Directives(text).Select(d => new string(d.TrimStart('#').TrimStart().TakeWhile(char.IsLetter).ToArray()))];

    // Whether the text holds a conditional-compilation directive (#if, #elif, #else, #endif) on a line of its own: the
    // code that is on and the code that is off cannot be told apart by reading tokens, so a reader that needs the
    // difference refuses such a text.
    internal static bool HasConditionalCompilation(string text) =>
        DirectiveNames(text).Any(name => name is "if" or "elif" or "else" or "endif");

    // The tokens between the opening brace at `open` and the brace that closes it; none when it never closes.
    private static List<CodeToken> BodyFrom(IReadOnlyList<CodeToken> code, int open)
    {
        var close = ClosingBrace(code, open);
        return close < 0 ? [] : [.. code.Skip(open + 1).Take(close - open - 1)];
    }

    // The index of the brace that closes the one at `open`; -1 when it never closes.
    private static int ClosingBrace(IReadOnlyList<CodeToken> code, int open)
    {
        var depth = 0;
        for (var i = open; i < code.Count; i++)
        {
            if (code[i].Kind != CodeToken.Kinds.Punct) continue;
            depth += code[i].Text == "{" ? 1 : code[i].Text == "}" ? -1 : 0;
            if (depth == 0) return i;
        }

        return -1;
    }

    // The index of the first place the tokens hold the code of the snippet in a row, token for token; -1 when none. A
    // snippet that holds no code (empty, white space, a comment) or ends in a literal or comment that never closes is
    // no search: it would match everywhere or only a part of what was written, so it throws ArgumentException.
    internal static int IndexOf(IReadOnlyList<CodeToken> tokens, string snippet, int from = 0)
    {
        var wanted = Wanted(snippet);
        for (var i = from; i + wanted.Length <= tokens.Count; i++)
            if (wanted.Select((w, k) => tokens[i + k].Text == w).All(x => x)) return i;
        return -1;
    }

    private static string[] Wanted(string snippet)
    {
        var lexed = CodeLexer.Lex(snippet);
        var wanted = lexed.Where(t => t.IsCode).SelectMany(Brackets).Select(t => t.Text).ToArray();
        if (wanted.Length > 0 && lexed.All(t => t.Kind != CodeToken.Kinds.Malformed)) return wanted;
        throw new ArgumentException($"the snippet is not code that can be looked for: {snippet}", nameof(snippet));
    }

    internal static bool Holds(IReadOnlyList<CodeToken> tokens, string snippet) => IndexOf(tokens, snippet) >= 0;

    private static string Render(List<CodeToken> tokens)
    {
        var output = new StringBuilder();
        CodeToken? previous = null;
        var spaced = false;
        foreach (var token in tokens)
        {
            if (token.Kind == CodeToken.Kinds.Space) { spaced = true; continue; }
            if (spaced && previous is { } before) output.Append(Separator(before, token));
            output.Append(token.Text);
            previous = token;
            spaced = false;
        }

        return output.ToString();
    }

    // What stands between two tokens that had white space between them. A directive keeps the line end before it, or it
    // would no longer start its line.
    private static string Separator(CodeToken left, CodeToken right)
    {
        if (right.Kind == CodeToken.Kinds.Directive) return IsLineEnd(left.Text[^1]) ? "" : "\n";
        return NeedsSpace(left, right) ? " " : "";
    }

    // Whether the white space between two tokens must stay as one space.
    private static bool NeedsSpace(CodeToken left, CodeToken right)
    {
        if (left.Kind is CodeToken.Kinds.Comment or CodeToken.Kinds.Directive && IsLineEnd(left.Text[^1])) return false;
        var layout = Layout.Contains(left.Text) || Layout.Contains(right.Text);
        return !layout || NumberBeforePoint(left, right) || !StillTwoTokens(left, right);
    }

    private static bool IsLineEnd(char c) => c is '\n' or '\r' or '\u0085' or '\u2028' or '\u2029';

    private static bool NumberBeforePoint(CodeToken left, CodeToken right) =>
        left is { Kind: CodeToken.Kinds.Word } && char.IsDigit(left.Text[0]) && right.Text == ".";

    private static bool StillTwoTokens(CodeToken left, CodeToken right)
    {
        var joined = CodeLexer.Lex(left.Text + right.Text);
        return joined.Count == 2 && joined[0].Text == left.Text && joined[1].Text == right.Text;
    }
}
