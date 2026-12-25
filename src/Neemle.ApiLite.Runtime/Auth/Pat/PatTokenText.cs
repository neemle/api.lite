namespace Neemle.ApiLite;

internal static class PatTokenText
{
    private const string Symbols = "._~+/=-";

    internal static bool Within(string token, int maxLength) => token.Length <= maxLength && token.All(IsAllowed);

    internal static string Prefix(string value, string name)
    {
        if (value.Length == 0 || !value.All(IsAllowed))
        {
            throw new ArgumentException("The value is empty or has a character a token cannot have.", name);
        }

        return value;
    }

    private static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || Symbols.Contains(c);
}
