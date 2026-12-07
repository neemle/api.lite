using Neemle.ApiLite.Tests;

namespace PackCheck;

// The parts of a bracketed list in code tokens: the tokens between the bracket at `open` and its partner, split at the
// commas of its own level. A bracket, comma or quote in a string or a comment is not a token of code. A bracket is
// closed by its own kind: ( by ), [ and ?[ by ], { by }, so a list whose brackets cross has no partner. A comma that
// separates the type arguments of a generic type splits like any other comma; the lists this check reads (literals,
// new expressions, initializers) hold none at their own level, and one that did would give a part count that is
// refused, never one that is accepted.
internal static class CodeParts
{
    private static readonly string[] Opens = ["(", "[", "{", "?["];

    private static readonly string[] Closes = [")", "]", "}"];

    // The index of the bracket that closes the one at `open`; -1 when it never closes, another kind closes it, or the
    // token at `open` is no opening bracket.
    internal static int Close(IReadOnlyList<CodeToken> tokens, int open) =>
        IsOpener(tokens, open) ? Partner(tokens, open) : -1;

    private static bool IsOpener(IReadOnlyList<CodeToken> tokens, int at) =>
        at >= 0 && at < tokens.Count && tokens[at].Kind == CodeToken.Kinds.Punct && Opens.Contains(tokens[at].Text);

    // The index of the bracket that closes the opener at `open`, by the kinds it pairs with; -1 when it does not.
    private static int Partner(IReadOnlyList<CodeToken> tokens, int open)
    {
        var expected = new Stack<string>();
        for (var i = open; i < tokens.Count; i++)
        {
            if (tokens[i].Kind != CodeToken.Kinds.Punct) continue;
            var text = tokens[i].Text;
            if (Opens.Contains(text)) expected.Push(Closer(text));
            else if (Closes.Contains(text) && (expected.Count == 0 || expected.Pop() != text)) return -1;
            if (expected.Count == 0) return i;
        }

        return -1;
    }

    private static string Closer(string open) => open switch { "(" => ")", "{" => "}", _ => "]" };

    // How far the token moves the depth: +1 for an opening bracket, -1 for a closing one, 0 for anything else.
    private static int Nesting(CodeToken token) =>
        token.Kind != CodeToken.Kinds.Punct ? 0 : Opens.Contains(token.Text) ? 1 : Closes.Contains(token.Text) ? -1 : 0;

    internal static List<List<CodeToken>> Parts(IReadOnlyList<CodeToken> tokens, int open)
    {
        var close = Close(tokens, open);
        return close < 0 ? [] : Split(tokens, open + 1, close);
    }

    // The tokens from `from` up to `to` (not included), split at the commas of their own level; an empty last part (a
    // list that ends in a comma) is dropped.
    internal static List<List<CodeToken>> Split(IReadOnlyList<CodeToken> tokens, int from, int to)
    {
        var parts = new List<List<CodeToken>> { new() };
        var depth = 0;
        for (var i = from; i < to; i++)
        {
            var token = tokens[i];
            depth += Nesting(token);
            if (token.Kind == CodeToken.Kinds.Punct && token.Text == "," && depth == 0) parts.Add([]);
            else parts[^1].Add(token);
        }

        if (parts[^1].Count == 0) parts.RemoveAt(parts.Count - 1);
        return parts;
    }
}
