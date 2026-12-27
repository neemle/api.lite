namespace Neemle.ApiLite;

internal static class AuthHeaderText
{
    private const string TokenSymbols = "!#$%&'*+-.^_`|~";

    internal static string Token(string? value, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (!value.All(IsTokenChar))
        {
            throw new ArgumentException("The value is not an HTTP token.", name);
        }

        return value;
    }

    internal static string? Parameter(string? value, string name)
    {
        if (value is null)
        {
            return null;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        if (!value.All(IsPrintableAscii) || HasUnescapedQuote(value))
        {
            throw new ArgumentException("The value cannot be written into a challenge header.", name);
        }

        return value;
    }

    private static bool IsPrintableAscii(char c) => c >= ' ' && c <= '~';

    internal static bool IsTokenChar(char c) => char.IsAsciiLetterOrDigit(c) || TokenSymbols.Contains(c);

    private static bool HasUnescapedQuote(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\')
            {
                i++;
                if (i == value.Length)
                {
                    return true;
                }
            }
            else if (value[i] == '"')
            {
                return true;
            }
        }

        return false;
    }
}
