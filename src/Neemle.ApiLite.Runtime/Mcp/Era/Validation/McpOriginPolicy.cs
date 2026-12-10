using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

// Who may call the MCP endpoint from a browser (UC-041 S7, decided OQ-019.5). A request is allowed when it carries no
// Origin header (a client that is no browser), when its one Origin is the request's own origin, or when the Origin is
// listed in McpOptions.AllowedOrigins; anything else is refused. The request's own origin is read from the request
// (Scheme, Host): X-Forwarded-* is never read, so behind a TLS-terminating proxy the host either configures ASP.NET's
// forwarded headers or lists its public origin. Stated limit: a forged Host header with an equal Origin passes.
internal static class McpOriginPolicy
{
    private const string OriginHeader = "Origin";
    private const string NullOrigin = "null";
    private const string SchemeSeparator = "://";
    private const int MaxPort = 65535;

    internal static bool Allows(HttpContext context)
    {
        var origin = context.Request.Headers[OriginHeader];
        if (origin.Count == 0) return true;
        if (origin.Count > 1 || Canonical(origin.ToString()) is not { } presented) return false;
        var request = context.Request;
        return presented == Canonical(request.Scheme + SchemeSeparator + request.Host.Value)
            || Listed(context).Any(entry => Canonical(entry) == presented);
    }

    private static IList<string> Listed(HttpContext context) =>
        context.RequestServices.GetService<ApiLiteOptions>()?.Mcp.AllowedOrigins ?? [];

    // The one form two spellings of an origin share: scheme://host:port with the scheme and host in lower case and the
    // port always written, or the literal null; null (no value) for anything that is not exactly scheme://host[:port],
    // so a path, a trailing slash, a user, a query, a comma list or an empty value is never an origin.
    private static string? Canonical(string value)
    {
        if (value == NullOrigin) return value;
        var split = value.IndexOf(SchemeSeparator, StringComparison.Ordinal);
        if (split < 0) return null;
        var scheme = value[..split].ToLowerInvariant();
        var authority = value[(split + SchemeSeparator.Length)..];
        var colon = authority.LastIndexOf(':');
        var hasPort = colon > authority.LastIndexOf(']');
        var host = hasPort ? authority[..colon] : authority;
        var port = hasPort ? authority[(colon + 1)..] : DefaultPort(scheme);
        if (DefaultPort(scheme).Length == 0 || host.Length == 0 || !authority.All(IsAuthorityChar)
            || !int.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number is < 1 or > MaxPort)
            return null;
        return scheme + SchemeSeparator + host.ToLowerInvariant() + ":" + number.ToString(CultureInfo.InvariantCulture);
    }

    private static string DefaultPort(string scheme) => scheme switch { "http" => "80", "https" => "443", _ => "" };

    private static bool IsAuthorityChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or '[' or ']' or ':';
}
