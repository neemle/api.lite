using System.Text.RegularExpressions;

namespace PackCheck;

// The generated C# is laid out by Neemle.CSharpComposer, which breaks a long call over lines. Tight removes the layout
// around punctuation and collapses the other whitespace runs, so a check reads the code and not where a line was
// broken. It is literal-aware: strings (regular, verbatim, interpolated, raw), char literals and comments are carried
// through byte for byte and only the code between them is normalised, so a pattern can never be satisfied, or
// missed, by what a literal or a comment says.
internal static class GeneratedLayout
{
    private const char Open = '\u0001';

    private const char Close = '\u0002';

    private static readonly Regex Literal = new(
        "(?<q>\"{3,})[\\s\\S]*?\\k<q>|(?:@\\$?|\\$@)\"(?:[^\"]|\"\")*\"|\\$?\"(?:\\\\.|[^\"\\\\\\n])*\""
        + "|'(?:\\\\u[0-9a-fA-F]{4}|\\\\.|[^'\\\\\\n])'|//[^\\n]*\\n?|/\\*[\\s\\S]*?\\*/",
        RegexOptions.CultureInvariant);

    private static readonly Regex Punctuation = new(@"\s*([(),.;{}\[\]])\s*", RegexOptions.CultureInvariant);

    private static readonly Regex Runs = new(@"\s+", RegexOptions.CultureInvariant);

    private static readonly Regex Placeholder = new(Open + @"(\d+)" + Close, RegexOptions.CultureInvariant);

    internal static string Tight(string text)
    {
        var lifted = new List<string>();
        var code = Literal.Replace(text, match =>
        {
            lifted.Add(match.Value);
            return Open + (lifted.Count - 1).ToString() + Close;
        });
        var normalised = Runs.Replace(Punctuation.Replace(code, "$1"), " ").Trim();
        return Placeholder.Replace(normalised, match => lifted[int.Parse(match.Groups[1].Value)]);
    }

    // The first match of the pattern that starts in code, and not inside a string, a char literal or a comment.
    internal static Match? Find(string text, string pattern)
    {
        var literals = Literal.Matches(text);
        foreach (Match match in Regex.Matches(text, pattern, RegexOptions.CultureInvariant))
            if (!literals.Any(l => match.Index > l.Index && match.Index < l.Index + l.Length))
                return match;
        return null;
    }
}
