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
        var pairs = Pairs.Of(code);
        for (var i = 0; i + 1 < code.Count; i++)
        {
            var name = code[i].Text;
            var named = exact ? name == namePrefix : name.StartsWith(namePrefix, StringComparison.Ordinal);
            if (code[i].Kind != CodeToken.Kinds.Word || !named) continue;
            var open = ParameterOpen(code, pairs, i + 1);
            var end = open < 0 ? -1 : pairs.List[open];
            if (end > 0 && code[end].Text == "{")
                yield return ([.. code.Skip(open + 1).Take(end - open - 2)], Body(code, end, pairs.Brace[end]));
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
        var open = nameAt + 1 < code.Count ? ParameterOpen(code, pairs, nameAt + 1) : -1;
        var end = open < 0 ? -1 : pairs.List[open];
        return end > 0 && code[end].Text is "{" or "=>";
    }

    // The index of the parenthesis that opens the parameter list of a method whose name stands just before `at`: the
    // token at `at` itself, or the one after the generic parameter list that starts there; -1 when there is none.
    private static int ParameterOpen(IReadOnlyList<CodeToken> code, Pairs pairs, int at)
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
    private sealed record Pairs(int[] List, int[] Generic, int[] Brace)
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

    // How far after a needle CountBefore looks for the next code token. The layout between the needle and its follower
    // is a few characters; white space or comments that run on for more than this are not looked across and the match
    // is not counted. That bounds the work per match, so the count takes time that follows the length of the text.
    private const int Reach = 1024;

    // A token that ends this close to the end of the window that was read may be cut by it, and is not trusted.
    private const int Margin = 8;

    // How many times the needle stands in the text with one of the followers as the next code token after it. A match
    // that goes on (`.ContinueWith(...)` chained onto an awaited call) is the same text with another expression on its
    // end, and is not counted; the layout between the needle and the follower is not looked at (up to Reach characters
    // of it).
    internal static int CountBefore(string text, string needle, params string[] followers)
    {
        var n = 0;
        var longest = followers.Select(f => f.Length).DefaultIfEmpty(0).Max();
        for (var i = text.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(needle, i + needle.Length, StringComparison.Ordinal))
        {
            if (NextIsOneOf(text, i + needle.Length, followers, longest)) n++;
        }

        return n;
    }

    // Whether the first code token at or after `from` is one of the followers, read from a window of the text that
    // doubles until the answer is known or the Reach is passed.
    private static bool NextIsOneOf(string text, int from, string[] followers, int longest)
    {
        var limit = Reach + Margin + Math.Max(longest, 4) + 1;
        for (var width = 32; ; width = Math.Min(width * 2, limit))
        {
            var window = text.Substring(from, Math.Min(width, text.Length - from));
            if (Verdict(window, from + width >= text.Length, followers, longest) is { } known) return known;
            if (width == limit) return false;
        }
    }

    // The answer of NextIsOneOf from a window that is the whole rest of the text or only the start of it; null when
    // the window cannot tell: it holds nothing but layout, or it ends in the middle of the token that matters.
    private static bool? Verdict(string window, bool whole, string[] followers, int longest)
    {
        var at = 0;
        foreach (var token in CodeLexer.Lex(window))
        {
            if (at >= Reach) return false;
            if (token.Kind is CodeToken.Kinds.Space or CodeToken.Kinds.Comment or CodeToken.Kinds.Directive)
            {
                at += token.Text.Length;
                continue;
            }

            return Decided(token, whole || at + token.Text.Length <= window.Length - Margin, followers, longest);
        }

        return whole ? false : null;
    }

    // Whether the first token that is not layout is a follower. A word, string or char that may be cut by the window
    // (`sure` is false) cannot be one when it is already longer than every follower; an operator (which is read as
    // single brackets, `>>` as two) and any shorter token are not yet known. A malformed token is no code, and it runs
    // to the end of the text.
    private static bool? Decided(CodeToken token, bool sure, string[] followers, int longest)
    {
        if (token.Kind == CodeToken.Kinds.Malformed) return sure ? false : null;
        if (sure) return followers.Contains(Brackets(token).First().Text);
        return token.Kind != CodeToken.Kinds.Punct && token.Text.Length > longest ? false : null;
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
