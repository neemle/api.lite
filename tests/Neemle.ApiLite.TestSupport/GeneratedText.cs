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
        string text, string namePrefix, bool exact = false) =>
        DeclarationsIn(Code(text), namePrefix, exact).Select(d => (d.Parameters, d.Body));

    // Each of them with the place of its name in the code.
    internal static IEnumerable<(int At, List<CodeToken> Parameters, List<CodeToken> Body)> DeclarationsIn(
        List<CodeToken> code, string namePrefix, bool exact = false)
    {
        var pairs = Pairs.Of(code);
        for (var i = 0; i + 1 < code.Count; i++)
        {
            var name = code[i].Text;
            var named = exact ? name == namePrefix : name.StartsWith(namePrefix, StringComparison.Ordinal);
            if (!named || !CouldDeclare(code, i)) continue;
            var open = ParameterOpen(code, pairs, i + 1);
            var end = open < 0 ? -1 : pairs.List[open];
            if (end > 0 && code[end].Text == "{")
                yield return (i, [.. code.Skip(open + 1).Take(end - open - 2)], Body(code, end, pairs.Brace[end]));
        }
    }

    // Whether the name at `nameAt` declares a method or a local function (a parameter list, then a body in braces or
    // `=>`) and is not a call.
    internal static bool IsDeclaration(IReadOnlyList<CodeToken> code, int nameAt) =>
        Declares(code, Pairs.Of(code), nameAt);

    // Every place in the code that declares a method or a local function, as IsDeclaration says it of each, in one
    // pass; a caller that asks of many places asks here once.
    internal static HashSet<int> DeclaredNames(IReadOnlyList<CodeToken> code)
    {
        var pairs = Pairs.Of(code);
        return [.. Enumerable.Range(0, code.Count).Where(i => Declares(code, pairs, i))];
    }

    private static bool Declares(IReadOnlyList<CodeToken> code, Pairs pairs, int nameAt)
    {
        if (!CouldDeclare(code, nameAt)) return false;
        var open = nameAt + 1 < code.Count ? ParameterOpen(code, pairs, nameAt + 1) : -1;
        var end = open < 0 ? -1 : pairs.List[open];
        return end > 0 && code[end].Text is "{" or "=>";
    }

    private static readonly HashSet<string> NotNames =
    [
        "if", "while", "for", "foreach", "switch", "using", "lock", "catch", "fixed", "return", "throw", "await", "new",
        "typeof", "sizeof", "nameof", "default", "checked", "unchecked",
    ];

    // What can stand before the name of a method: the end of its return type (a name, `>`, `]`, `)`, `?`, `*`) or of the
    // member before it (`{`, `}`, `;`), and nothing before the first. After `new`, `=`, `=>`, `.` or an operator the
    // same words are an object creation or a call, and a keyword that takes a parenthesis (`if`, `while`) is no name.
    private static readonly HashSet<string> BeforeName = ["{", "}", ";", ">", "]", ")", "?", "*"];

    private static bool CouldDeclare(IReadOnlyList<CodeToken> code, int nameAt) =>
        Identifier(code[nameAt]) && (nameAt == 0 || EndsSomething(code[nameAt - 1]));

    private static bool Identifier(CodeToken token) =>
        token.Kind == CodeToken.Kinds.Word && (char.IsLetter(token.Text[0]) || token.Text[0] is '_' or '@')
        && !NotNames.Contains(token.Text);

    private static bool EndsSomething(CodeToken before) =>
        before.Kind == CodeToken.Kinds.Word ? !NotNames.Contains(before.Text) : BeforeName.Contains(before.Text);

    // The index of the parenthesis that opens the parameter list of a method whose name stands just before `at`: the
    // token at `at` itself, or the one after the generic parameter list that starts there; -1 when there is none.
    internal static int ParameterOpen(IReadOnlyList<CodeToken> code, Pairs pairs, int at)
    {
        var open = code[at].Text == "<" ? pairs.Generic[at] : at;
        return open >= 0 && open < code.Count && code[open].Text == "(" ? open : -1;
    }

    private static readonly HashSet<string> NotGeneric = [";", "{", "}", "(", ")"];

    // Where each bracket of the code ends, every one found in one pass over the code (reading on from every opener
    // takes a number of steps that is the square of the length of a text of openers that never close). Each array has
    // a place for every token and holds -1 for a token that opens nothing or whose bracket never closes:
    //   List: the index of the token after the parenthesis that closes the one at that place;
    //   Generic: the index of the token after the `>` that closes the generic list opened by the `<` at that place,
    //     -1 when the text goes on to a token that no generic list holds (; { } ( )) or never closes;
    //   Brace: the index of the brace that closes the one at that place.
    internal sealed record Pairs(int[] List, int[] Generic, int[] Brace)
    {
        internal static Pairs Of(IReadOnlyList<CodeToken> code) =>
            new(ListEnds(code), GenericEnds(code), BraceEnds(code));

        private static int[] ListEnds(IReadOnlyList<CodeToken> code)
        {
            var (ends, open) = (None(code.Count), new Stack<int>());
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].Kind != CodeToken.Kinds.Punct) continue;
                if (code[i].Text == "(") open.Push(i);
                else if (code[i].Text == ")" && open.Count > 0) ends[open.Pop()] = i + 1 < code.Count ? i + 1 : -1;
            }

            return ends;
        }

        private static int[] GenericEnds(IReadOnlyList<CodeToken> code)
        {
            var (ends, open) = (None(code.Count), new Stack<int>());
            for (var i = 0; i < code.Count; i++)
            {
                var text = code[i].Text;
                if (text == "<") open.Push(i);
                else if (text == ">" && open.Count > 0) ends[open.Pop()] = i + 1;
                else if (NotGeneric.Contains(text)) open.Clear();
            }

            return ends;
        }

        private static int[] BraceEnds(IReadOnlyList<CodeToken> code)
        {
            var (ends, open) = (None(code.Count), new Stack<int>());
            for (var i = 0; i < code.Count; i++)
            {
                if (code[i].Kind != CodeToken.Kinds.Punct) continue;
                if (code[i].Text == "{") open.Push(i);
                else if (code[i].Text == "}" && open.Count > 0) ends[open.Pop()] = i;
            }

            return ends;
        }

        private static int[] None(int length) => Enumerable.Repeat(-1, length).ToArray();
    }

    // How far after a needle CountBefore looks for the next code token: the layout (white space, comments, directives)
    // between the needle and its follower may be this many characters, or fewer; a follower beyond it is not counted.
    // The layout between them in generated code is a few characters. The bound keeps the work per match constant, so
    // the count takes time that follows the length of the text.
    private const int Reach = 1024;

    // How many times the needle stands in the code of the text with one of the followers as the next code token after
    // it. The needle is looked for as text, but where it stands must be code: it may not begin inside a string, a char
    // or a comment, nor run into a comment, a directive or a literal that never closes (a string it holds is whole). A
    // match that goes on (`.ContinueWith(...)` chained onto an awaited call) is the same text with another expression
    // on its end, and is not counted; the layout between the needle and the follower is not looked at (up to Reach
    // characters of it). The text is read once, so the work follows its length; an empty needle is no search.
    internal static int CountBefore(string text, string needle, params string[] followers)
    {
        ArgumentException.ThrowIfNullOrEmpty(needle);
        var map = new TokenMap(text);
        var n = 0;
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            if (map.InCode(i, needle.Length) && map.NextIsOneOf(i + needle.Length, followers)) n++;
        }

        return n;
    }

    // The tokens of a text with the place of each character, so that what a place is can be asked in constant time.
    private sealed class TokenMap
    {
        private readonly List<CodeToken> tokens;

        private readonly int[] owner;

        private readonly int[] starts;

        private readonly int[] unreadable;

        internal TokenMap(string text)
        {
            tokens = CodeLexer.Lex(text);
            (owner, starts, unreadable) = (new int[text.Length], new int[tokens.Count], new int[text.Length + 1]);
            var at = 0;
            for (var t = 0; t < tokens.Count; t++)
            {
                starts[t] = at;
                var bad = tokens[t].Kind is CodeToken.Kinds.Comment or CodeToken.Kinds.Directive
                    or CodeToken.Kinds.Malformed;
                for (var k = 0; k < tokens[t].Text.Length; k++, at++)
                    (owner[at], unreadable[at + 1]) = (t, unreadable[at] + (bad ? 1 : 0));
            }
        }

        // Whether the characters from `at` for `length` are code: none of them in a comment, a directive or a literal
        // that never closes, and a string or a char that they touch is whole inside them.
        internal bool InCode(int at, int length)
        {
            if (unreadable[at + length] != unreadable[at]) return false;
            var (first, last) = (owner[at], owner[at + length - 1]);
            return (!IsLiteral(first) || starts[first] == at)
                && (!IsLiteral(last) || starts[last] + tokens[last].Text.Length == at + length);
        }

        private bool IsLiteral(int token) => tokens[token].Kind is CodeToken.Kinds.String or CodeToken.Kinds.Char;

        // Whether the first token that is not layout, from `from` on, is one of the followers. What is left of a token
        // the needle ended in the middle of is the token.
        internal bool NextIsOneOf(int from, string[] followers)
        {
            if (from >= owner.Length) return false;
            var gap = 0;
            for (var t = owner[from]; t < tokens.Count; t++)
            {
                var offset = Math.Max(from - starts[t], 0);
                var layout = tokens[t].Kind is CodeToken.Kinds.Space or CodeToken.Kinds.Comment
                    or CodeToken.Kinds.Directive;
                if (!layout) return gap <= Reach && IsOneOf(tokens[t], offset, followers);
                gap += tokens[t].Text.Length - offset;
                if (gap > Reach) return false;
            }

            return false;
        }

        // Whether the token from `offset` is a follower. A malformed token is no code; `>>` and `>>>` are read as single
        // `>` tokens, so that a generic list that closes two at once is followed by what follows the second.
        private static bool IsOneOf(CodeToken token, int offset, string[] followers)
        {
            if (token.Kind == CodeToken.Kinds.Malformed) return false;
            var length = token.Text.Length - offset;
            if (token.Kind == CodeToken.Kinds.Punct)
                return followers.Contains(Brackets(token with { Text = token.Text[offset..] }).First().Text);
            return followers.Any(f => f.Length == length && string.CompareOrdinal(token.Text, offset, f, 0, length) == 0);
        }
    }

    // The text with every comment, directive, raw string and literal that never closes written as white space of the same
    // length, so that a reader of the text by a pattern sees the code and every place keeps its index.
    internal static string WithoutNonCode(string text) => string.Concat(CodeLexer.Lex(text).Select(Blank));

    private static string Blank(CodeToken token) =>
        token.Kind is CodeToken.Kinds.Comment or CodeToken.Kinds.Directive or CodeToken.Kinds.Malformed
        || token is { Kind: CodeToken.Kinds.String } && token.Text.TrimStart('$').StartsWith("\"\"\"", StringComparison.Ordinal)
            ? new string(' ', token.Text.Length)
            : token.Text;

    // The braces that enclose the token at `at`, the innermost first, each with the place of its closing brace.
    internal static List<(int Open, int Close)> EnclosingBraces(IReadOnlyList<CodeToken> code, int at)
    {
        var (pairs, open) = (Pairs.Of(code), new Stack<int>());
        for (var i = 0; i < at; i++)
        {
            if (code[i].Text == "{") open.Push(i);
            else if (code[i].Text == "}" && open.Count > 0) open.Pop();
        }

        return [.. open.Select(o => (o, pairs.Brace[o]))];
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

    // The tokens between the opening brace at `open` and the brace at `close`; none when it never closes (-1).
    private static List<CodeToken> Body(IReadOnlyList<CodeToken> code, int open, int close) =>
        close < 0 ? [] : [.. code.Skip(open + 1).Take(close - open - 1)];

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
