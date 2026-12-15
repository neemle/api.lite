using System.Text.RegularExpressions;

namespace Neemle.ApiLite;

public static class ValidationPattern
{
    internal const int MaxValueLength = 1000;

    private static long timeouts;

    internal static long TimeoutCount => Interlocked.Read(ref timeouts);

    public static bool IsMatch(Regex regex, string value)
    {
        if (value is { Length: > MaxValueLength }) return false;

        try
        {
            return regex.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            Interlocked.Increment(ref timeouts);
            return false;
        }
    }
}
