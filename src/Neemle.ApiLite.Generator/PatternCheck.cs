using System;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Neemle.ApiLite.Generator;

internal delegate Regex RegexFactory(string pattern, RegexOptions options, TimeSpan timeout);

internal static class PatternCheck
{
    internal const RegexOptions Options = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
    internal const int TimeoutMilliseconds = 250;
    internal const int MaxLength = 1000;

    internal static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(TimeoutMilliseconds);

    internal static bool TryBuild(string? pattern, out string reason) => TryBuild(pattern, Create, out reason);

    internal static bool TryBuild(string? pattern, RegexFactory build, out string reason)
    {
        if (pattern is null || pattern.Length == 0)
        {
            reason = "pattern is empty";
            return false;
        }

        if (pattern.Length > MaxLength)
        {
            reason = "pattern is longer than " + MaxLength.ToString(CultureInfo.InvariantCulture) + " characters";
            return false;
        }

        try
        {
            build(pattern, Options, Timeout);
            reason = "";
            return true;
        }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException)
        {
            reason = OneLine(e.Message);
            return false;
        }
    }

    private static Regex Create(string pattern, RegexOptions options, TimeSpan timeout) =>
        new(pattern, options, timeout);

    private static string OneLine(string text) => string.Concat(text.Select(c =>
        char.IsControl(c) || c is '\u2028' or '\u2029'
            ? "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture)
            : c.ToString()));
}
