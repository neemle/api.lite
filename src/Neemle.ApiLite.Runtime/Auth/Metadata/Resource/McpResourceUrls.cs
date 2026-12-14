namespace Neemle.ApiLite;

internal sealed class McpResourceUrls
{
    private const string WellKnownPath = "/.well-known/oauth-protected-resource";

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
        var origin = Origin(options.PublicBaseUrl);
        var segments = options.McpPath.Trim('/');
        return new McpResourceUrls(origin, segments.Length == 0 ? "" : "/" + segments);
    }

    internal static void CheckStartUp(ApiLiteOptions options)
    {
        if (options.Auth.Mcp.Entries.Any(NeedsResourceUrl)) Of(options);
    }

    private static bool NeedsResourceUrl(AuthProviderEntry entry) =>
        entry.IsResourceServer
        || entry.Provider.Descriptor
            is { Kind: AuthSchemeKind.OAuth2 or AuthSchemeKind.OpenIdConnect } or { ResourceMetadata: not null };

    private static string Origin(string? written)
    {
        if (string.IsNullOrWhiteSpace(written)) throw Refused("is missing");
        if (!Uri.TryCreate(written, UriKind.Absolute, out var url)
            || (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp))
        {
            throw Refused("is not an absolute http or https URL");
        }

        if (Fault(url, written) is { } fault) throw Refused(fault);

        return url.Scheme + Uri.SchemeDelimiter + url.Authority;
    }

    private static string? Fault(Uri url, string written)
    {
        if (url.UserInfo.Length > 0) return "carries userinfo";
        if (url.Query.Length > 0) return "carries a query";
        if (url.Fragment.Length > 0) return "carries a fragment";
        if (!url.Host.All(char.IsAscii)) return "has a non-ASCII host; write it in its xn-- form";
        if (url.Scheme == Uri.UriSchemeHttp && !AuthDescriptorText.IsOnLoopback(written))
        {
            return "uses http on a host other than localhost, 127.0.0.1 and [::1]; use https";
        }

        return url.AbsolutePath.Trim('/').Length > 0 ? "carries a path; only scheme, host and port are taken" : null;
    }

    private static InvalidOperationException Refused(string reason) =>
        new("Neemle.ApiLite: ApiLiteOptions.PublicBaseUrl " + reason + ". The MCP surface has a provider that needs "
            + "the canonical resource URL, which is built from it.");
}
