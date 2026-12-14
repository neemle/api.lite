namespace Neemle.ApiLite;

internal static class AuthDescriptorText
{
    private const string SecurePrefix = "https://";
    private const string PlainPrefix = "http://";

    private static readonly string[] WebPrefixes = [SecurePrefix, PlainPrefix];
    private static readonly string[] LoopbackHosts = ["localhost", "127.0.0.1", "[::1]"];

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

    internal static string IssuerUrl(string? value, string name)
    {
        if (value is null || !IsIssuer(value))
        {
            throw new ArgumentException(
                "The value is not an https issuer URL, or an http one on a loopback host, without userinfo, "
                + "query and fragment.",
                name);
        }

        return value;
    }

    internal static string QueryName(string value, string name)
    {
        if (value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            throw new ArgumentException("A query parameter name has no whitespace and no control character.", name);
        }

        return value;
    }

    private static bool IsIssuer(string value) =>
        IsWebUrl(value)
        && !value.Contains('?')
        && (value.StartsWith(SecurePrefix, StringComparison.OrdinalIgnoreCase) || IsOnLoopback(value));

    internal static bool IsOnLoopback(string value)
    {
        var authority = value[PlainPrefix.Length..].Split('/')[0];
        return LoopbackHosts.Any(host =>
            authority.Equals(host, StringComparison.OrdinalIgnoreCase)
            || authority.StartsWith(host + ":", StringComparison.OrdinalIgnoreCase));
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
