using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Tests;

// The generated C# is laid out by Neemle.CSharpComposer, which since 0.7.1 breaks the arguments of a call over lines
// once it passes 120 columns and drops redundant parentheses. A test that looks for a statement by its text compares
// the two texts through Compact: white space next to ( ) , ; { } [ ] . < > : ? is removed, any other run of white
// space is one space and the ends are trimmed, so the comparison is about the tokens and not about where a line was
// broken. Both sides go through it.
internal static class GeneratedText
{
    internal static string Compact(string text) =>
        Regex.Replace(Regex.Replace(text, @"\s*([(),.;{}\[\]<>:?])\s*", "$1"), @"\s+", " ").Trim();
}
