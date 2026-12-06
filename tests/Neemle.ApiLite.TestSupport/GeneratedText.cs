using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Tests;

// The generated C# is laid out by Neemle.CSharpComposer, which since 0.7.1 breaks the arguments of a call over lines
// once it passes 120 columns and drops redundant parentheses. A test that looks for a statement by its text compares
// the two texts through Compact, which leaves the tokens and the single spaces between words alone and removes the
// layout around punctuation, so the comparison is about the code and not about where a line was broken.
internal static class GeneratedText
{
    private static readonly Regex Punctuation = new(@"\s*([(),;{}:?<>\[\]])\s*", RegexOptions.CultureInvariant);

    private static readonly Regex Runs = new(@"\s+", RegexOptions.CultureInvariant);

    internal static string Compact(string text) => Runs.Replace(Punctuation.Replace(text, "$1"), " ").Trim();
}
