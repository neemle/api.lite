using Neemle.ApiLite.Tests;

namespace PackCheck;

// The parts of a bracketed list in code tokens: the tokens between the bracket at `open` and its partner, split at the
// commas of its own level. A bracket, comma or quote in a string or a comment is not a token of code.
internal static class CodeParts
{
    private static readonly string[] Opens = ["(", "[", "{"];

    private static readonly string[] Closes = [")", "]", "}"];

    internal static List<List<CodeToken>> Parts(IReadOnlyList<CodeToken> tokens, int open)
    {
        var parts = new List<List<CodeToken>> { new() };
        var depth = 0;
        for (var i = open; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var punct = token.Kind == CodeToken.Kinds.Punct;
            if (punct && Opens.Contains(token.Text) && depth++ == 0) continue;
            if (punct && Closes.Contains(token.Text) && --depth == 0) return Trimmed(parts);
            if (punct && token.Text == "," && depth == 1) parts.Add([]);
            else parts[^1].Add(token);
        }

        return [];
    }

    private static List<List<CodeToken>> Trimmed(List<List<CodeToken>> parts)
    {
        if (parts.Count > 0 && parts[^1].Count == 0) parts.RemoveAt(parts.Count - 1);
        return parts;
    }
}
