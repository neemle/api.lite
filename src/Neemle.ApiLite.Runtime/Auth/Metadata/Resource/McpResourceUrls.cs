namespace Neemle.ApiLite;

internal sealed class McpResourceUrls
{
    private const string WellKnownPath = "/.well-known/oauth-protected-resource";

    private const string SegmentRule =
        "each segment takes only A-Z a-z 0-9 - . _ ~ and none is empty, '.' or '..'";

    private McpResourceUrls(string origin, string path)
    {
        Resource = origin + path;
        MetadataPath = WellKnownPath + path;
        MetadataUrl = origin + MetadataPath;
    }

    internal string Resource { get; }

    internal string MetadataPath { get; }

    internal string MetadataUrl { get; }

    internal static McpResourceUrls Of(ApiLiteOptions options)
    {
        var url = BaseUrl(options.PublicBaseUrl);
        var prefix = CanonicalPath(url.AbsolutePath) ?? throw Refused(
            "PublicBaseUrl", "has a path that cannot appear in the canonical resource URL; " + SegmentRule);
        var route = (options.McpPath.StartsWith('~') ? null : CanonicalPath(options.McpPath)) ?? throw Refused(
            "McpPath",
            "cannot appear in the canonical resource URL; " + SegmentRule + ", and it does not start with '~'");
        return new McpResourceUrls(url.Scheme + Uri.SchemeDelimiter + url.Authority, prefix + route);
    }

    internal static McpResourceUrls? CheckStartUp(ApiLiteOptions options) =>
        options.Auth.Mcp.Entries.Any(NeedsResourceUrl) ? Of(options) : null;

    internal static AuthSchemeDescriptor[] Advertised(ApiLiteOptions options) =>
        [.. options.Auth.Mcp.Providers.Select(provider => provider.Descriptor).Where(IsAdvertised)];

    private static bool IsAdvertised(AuthSchemeDescriptor descriptor) =>
        descriptor
            is { Kind: AuthSchemeKind.OAuth2 or AuthSchemeKind.OpenIdConnect } or { ResourceMetadata: not null };

    private static bool NeedsResourceUrl(AuthProviderEntry entry) =>
        entry.IsResourceServer || IsAdvertised(entry.Provider.Descriptor);

    private static Uri BaseUrl(string? written)
    {
        if (string.IsNullOrWhiteSpace(written)) throw Refused("PublicBaseUrl", "is missing");
        var text = written.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw Refused("PublicBaseUrl", "is not an absolute http or https URL");
        }

        return Fault(url, text) is { } fault ? throw Refused("PublicBaseUrl", fault) : url;
    }

    private static string? Fault(Uri url, string text)
    {
        if (url.UserInfo.Length > 0) return "carries userinfo";
        if (url.Query.Length > 0) return "carries a query";
        if (url.Fragment.Length > 0) return "carries a fragment";
        if (!url.Host.All(char.IsAscii)) return "has a non-ASCII host; write it in its xn-- form";
        if (url.Scheme == Uri.UriSchemeHttp && !AuthDescriptorText.IsOnLoopback(text))
        {
            return "uses http on a host other than localhost, 127.0.0.1 and [::1]; use https";
        }

        return null;
    }

    private static string? CanonicalPath(string written)
    {
        var path = written.Trim('/');
        if (path.Length == 0) return "";
        return path.Split('/').All(IsSegment) ? "/" + path : null;
    }

    private static bool IsSegment(string segment) =>
        segment.Length > 0 && segment != "." && segment != ".."
        && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~');

    private static InvalidOperationException Refused(string option, string reason) =>
        new("Neemle.ApiLite: ApiLiteOptions." + option + " " + reason + ". The MCP surface has a provider that needs "
            + "the canonical resource URL, which is built from it.");
}
