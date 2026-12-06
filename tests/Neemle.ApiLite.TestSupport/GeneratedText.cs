using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Tests;

// The generated C# is laid out by Neemle.CSharpComposer, which since 0.7.1 breaks the arguments of a call over lines
// once it passes 120 columns and drops redundant parentheses. A test that looks for a statement by its text compares
// the two texts through Compact, which leaves the tokens and the single spaces between words alone and removes the
// layout around punctuation, so the comparison is about the code and not about where a line was broken.
//
// Compact is literal-aware: strings (regular, verbatim, interpolated and raw), char literals and comments are carried
// through byte for byte, and only the code between them is normalised. Two texts whose literals or comments differ,
// whatever the difference (a space after a comma inside a string, a different comment), never compare equal.
internal static class GeneratedText
{
    private const char Open = '\u0001';

    private const char Close = '\u0002';

    // One alternative per kind of text that is not code, the longer opener first: a raw string (three or more quotes,
    // closed by the same number), a verbatim string, a regular or interpolated string, a char literal, a line comment
    // and a block comment. A literal that is never closed is not matched and stays code.
    private static readonly Regex Literal = new(
        "(?<q>\"{3,})[\\s\\S]*?\\k<q>|(?:@\\$?|\\$@)\"(?:[^\"]|\"\")*\"|\\$?\"(?:\\\\.|[^\"\\\\\\n])*\""
        + "|'(?:\\\\u[0-9a-fA-F]{4}|\\\\.|[^'\\\\\\n])'|//[^\\n]*\\n?|/\\*[\\s\\S]*?\\*/",
        RegexOptions.CultureInvariant);

    private static readonly Regex Punctuation = new(@"\s*([(),;{}:?<>\[\]])\s*", RegexOptions.CultureInvariant);

    private static readonly Regex Runs = new(@"\s+", RegexOptions.CultureInvariant);

    private static readonly Regex Placeholder = new(Open + @"(\d+)" + Close, RegexOptions.CultureInvariant);

    internal static string Compact(string text)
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
}
