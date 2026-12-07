using System.Text;

namespace Neemle.ApiLite.Tests;

// The value of a regular string literal as C# reads it: the text between the quotes with every escape decoded
// (\\ \" \' \0 \a \b \f \n \r \t \v, \u and four hex digits, \U and eight, \x and one to four). A literal that is not a
// regular string (verbatim, interpolated, raw), or holds an escape that is no escape, has no value here.
internal static class StringValue
{
    private const string Simple = "\\\"'0abfnrtv";

    private const string Decoded = "\\\"'\0\a\b\f\n\r\t\v";

    // The value of the literal as it is written, with its quotes; null when it has none.
    internal static string? Of(string literal)
    {
        if (literal.Length < 2 || literal[0] != '"' || literal[^1] != '"' || literal.StartsWith("\"\"\"")) return null;
        var value = new StringBuilder();
        for (var i = 1; i < literal.Length - 1; i++)
        {
            if (literal[i] != '\\')
            {
                value.Append(literal[i]);
                continue;
            }

            var (text, next) = Escape(literal, i + 1);
            if (text is null) return null;
            value.Append(text);
            i = next - 1;
        }

        return value.ToString();
    }

    // The text of the escape whose letter is at `at` (after the backslash) and the index after it; null text when it
    // is no escape. The closing quote is never part of one.
    private static (string? Text, int End) Escape(string literal, int at)
    {
        if (at >= literal.Length - 1) return (null, at);
        var simple = Simple.IndexOf(literal[at]);
        return simple >= 0 ? (Decoded[simple].ToString(), at + 1) : Numeric(literal, at);
    }

    // \u and four hex digits, \U and eight, \x and one to four.
    private static (string? Text, int End) Numeric(string literal, int at)
    {
        var letter = literal[at];
        var most = MostDigits(letter);
        var end = HexEnd(literal, at + 1, most);
        var count = end - at - 1;
        var complete = most > 0 && count > 0 && (letter == 'x' || count == most);
        return complete ? (Char(Convert.ToUInt32(literal[(at + 1)..end], 16)), end) : (null, at);
    }

    private static int MostDigits(char letter) => letter switch { 'u' => 4, 'U' => 8, 'x' => 4, _ => 0 };

    // The index after the run of at most `most` hex digits that starts at `from`; the closing quote ends it.
    private static int HexEnd(string literal, int from, int most)
    {
        var end = from;
        while (end < literal.Length - 1 && end - from < most && Uri.IsHexDigit(literal[end])) end++;
        return end;
    }

    // The character or surrogate pair of a code point; null for a value no string holds (C# refuses \U above 10FFFF,
    // and a value of 0x80000000 and up is above it, not negative). A \U escape of a surrogate is a lone surrogate.
    private static string? Char(uint codePoint) =>
        codePoint <= 0xFFFF ? ((char)codePoint).ToString()
        : codePoint <= 0x10FFFF ? char.ConvertFromUtf32((int)codePoint) : null;
}
