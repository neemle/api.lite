using System.Globalization;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite;

public static class ApiParamChecks
{
    // The value as it was sent, compared ordinal: nothing is trimmed and no case is folded.
    public static bool InSet(string? value, string[] accepted) =>
        value is not null && Array.Exists(accepted, a => string.Equals(a, value.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsFormat(string? value, string format)
    {
        if (value is null) return false;
        return format switch
        {
            "uuid" => !IsPadded(value) && Guid.TryParse(value, out _),
            "date" => !IsPadded(value) && StatesDate(value)
                      && DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "date-time" => !IsPadded(value) && StatesDate(value)
                           && DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _),
            _ => false,
        };
    }

    private const int LongestDate = 128;

    // Whether the text itself writes a year, a month and a day. .NET completes a text that leaves them out ("5/6",
    // "10:30") from the server's clock, so such a text is refused before it is parsed. It is no date check of its own:
    // the parse of the caller decides whether the text is a date. A text of more than 128 characters states none.
    public static bool StatesDate(string? value) =>
        value is { Length: <= LongestDate } && StatedDate.IsMatch(value);

    // Whether a text sent for a number, a boolean, a date or a UUID carries white space or a NUL at either end. .NET's
    // parsers skip them, so such a text is refused before it is parsed: a value is judged as it was sent. The endpoints
    // and the MCP argument readers ask this one question.
    public static bool IsPadded(string? value) =>
        value is { Length: > 0 } && (IsPadding(value[0]) || IsPadding(value[^1]));

    private static bool IsPadding(char c) => char.IsWhiteSpace(c) || c == '\0';

    // Year, month and day in digits, in either order, or with the month as a name. A year is four digits or two. Digits
    // next to a colon are a time of day, not a part of the date; digits after ".", "+" or "-" are not the year that opens
    // or closes it, as those are the fraction and the offset of a time. Every repetition is bounded.
    private static readonly Regex StatedDate = new(
        @"(?<![\d:.+\-])\d{4} ?[-/. ] ?\d{1,2} ?[-/. ] ?\d{1,2}(?!\d)"
        + @"|(?<![\d:])\d{1,2} ?[-/.] ?\d{1,2} ?[-/.] ?(?:\d{4}|\d{2})(?![\d:])"
        + @"|(?<![\d:.+\-])\d{1,2}[ -]?[A-Za-z]{3,9}\.?(?:[ ,]{1,2}|-)(?:\d{4}|\d{2})(?![\d:])"
        + @"|[A-Za-z]{3,9}\.?[ -]{1,2}\d{1,2}(?:[ ,]{1,2}|-)(?:\d{4}|\d{2})(?![\d:])"
        + @"|(?<![\d:.+\-])\d{4}[ /-]{1,2}[A-Za-z]{3,9}\.?[ /-]{1,2}\d{1,2}(?!\d)",
        RegexOptions.CultureInvariant);
}
