using System.Globalization;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite;

public static class ApiParamChecks
{
    // The value as it was sent, compared ordinal: nothing is trimmed and no case is folded.
    public static bool InSet(string? value, string[] accepted) =>
        value is not null && Array.IndexOf(accepted, value) >= 0;

    public static bool IsFormat(string? value, string format)
    {
        if (value is null) return false;
        return format switch
        {
            "uuid" => IsUnpadded(value) && Guid.TryParse(value, out _),
            "date" => StatesDate(value)
                      && DateOnly.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
            "date-time" => StatesDate(value)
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

    private static bool IsUnpadded(string value) => value.AsSpan().Trim().Length == value.Length;

    // Year, month and day in digits, in either order, or with the month as a name. A year is four digits or two. Digits
    // next to a colon are a time of day, not a part of the date. Every repetition is bounded.
    private static readonly Regex StatedDate = new(
        @"(?<![\d:])\d{4} ?[-/. ] ?\d{1,2} ?[-/. ] ?\d{1,2}(?!\d)"
        + @"|(?<![\d:])\d{1,2} ?[-/.] ?\d{1,2} ?[-/.] ?(?:\d{4}|\d{2})(?![\d:])"
        + @"|(?<![\d:])\d{1,2}[ -]?[A-Za-z]{3,9}\.?[ ,-]{1,2}(?:\d{4}|\d{2})(?![\d:])"
        + @"|[A-Za-z]{3,9}\.?[ -]{1,2}\d{1,2}[ ,-]{1,2}(?:\d{4}|\d{2})(?![\d:])"
        + @"|(?<![\d:])\d{4}[ /-]{1,2}[A-Za-z]{3,9}\.?[ /-]{1,2}\d{1,2}(?!\d)",
        RegexOptions.CultureInvariant);
}
