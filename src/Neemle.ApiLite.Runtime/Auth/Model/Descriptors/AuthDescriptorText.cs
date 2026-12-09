namespace Neemle.ApiLite;

internal static class AuthDescriptorText
{
    private static readonly string[] WebPrefixes = ["https://", "http://"];

    internal static string SchemeName(string? value, string name)
    {
        if (string.IsNullOrEmpty(value) || !value.All(IsSchemeNameChar))
        {
            throw new ArgumentException("The value is not an OpenAPI component name.", name);
        }

        return value;
    }

    internal static string ScopeName(string? value, string name)
    {
        if (string.IsNullOrEmpty(value) || !value.All(IsUnquotedVisible))
        {
            throw new ArgumentException("The value is not an OAuth scope name.", name);
        }

        return value;
    }

    internal static string Url(string? value, string name)
    {
        if (value is null || !IsWebUrl(value))
        {
            throw new ArgumentException(
                "The value is not an absolute http or https URL without userinfo and fragment.", name);
        }

        return value;
    }

    private static bool IsSchemeNameChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-';

    private static bool IsUnquotedVisible(char c) => c > ' ' && c <= '~' && c is not ('"' or '\\');

    private static bool IsWebUrl(string value) =>
        value.All(IsUnquotedVisible)
        && !value.Contains('#')
        && HasPlainAuthority(value)
        && Uri.TryCreate(value, UriKind.Absolute, out _);

    private static bool HasPlainAuthority(string value)
    {
        var prefix = WebPrefixes.FirstOrDefault(p => value.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return prefix is not null && !value[prefix.Length..].Split('/', '?')[0].Contains('@');
    }
}
