using System.Text.RegularExpressions;

namespace Neemle.ApiLite;

public static class ValidationPattern
{
    private static long timeouts;

    internal static long TimeoutCount => Interlocked.Read(ref timeouts);

    public static bool IsMatch(Regex regex, string value)
    {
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
