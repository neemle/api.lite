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
        var last = literal.Length - 1;
        var simple = at < last ? Simple.IndexOf(literal[at]) : -1;
        if (simple >= 0) return (Decoded[simple].ToString(), at + 1);
        var digits = at < last ? literal[at] switch { 'u' => 4, 'U' => 8, 'x' => 4, _ => 0 } : 0;
        var end = at + 1;
        while (digits > 0 && end < last && end - at <= digits && Uri.IsHexDigit(literal[end])) end++;
        var count = end - at - 1;
        var valid = digits > 0 && count > 0 && (literal[at] == 'x' || count == digits);
        return valid ? (Char(Convert.ToInt32(literal[(at + 1)..end], 16)), end) : (null, at);
    }

    // The character or surrogate pair of a code point; null for a value no string holds.
    private static string? Char(int codePoint) =>
        codePoint <= 0xFFFF ? ((char)codePoint).ToString()
        : codePoint <= 0x10FFFF ? char.ConvertFromUtf32(codePoint) : null;
}
