namespace Neemle.ApiLite;

internal sealed class ProviderChallenges
{
    private const string BearerToken = "Bearer";

    private const string InvalidToken = "invalid_token";

    private readonly Dictionary<IAuthenticationProvider, (AuthChallenge? Rejected, AuthChallenge? Broken)> byProvider =
        new(ReferenceEqualityComparer.Instance);

    private readonly AuthChallenge? missing;

    internal ProviderChallenges(IReadOnlyList<IAuthenticationProvider> providers, McpResourceUrls? urls = null)
    {
        foreach (var provider in providers)
        {
            var descriptor = provider.Descriptor;
            if (!McpResourceMetadataDocument.IsAdvertised(descriptor)) continue;
            var rejected = Full(descriptor, urls?.MetadataUrl, InvalidToken);
            byProvider[provider] = (rejected, new AuthChallenge(rejected.Scheme));
            missing ??= Full(descriptor, urls?.MetadataUrl, null);
        }
    }

    internal AuthChallenge? Missing() => missing;

    internal AuthChallenge? Rejected(IAuthenticationProvider provider) =>
        byProvider.GetValueOrDefault(provider).Rejected;

    internal AuthChallenge? Broken(IAuthenticationProvider provider) =>
        byProvider.GetValueOrDefault(provider).Broken;

    private static AuthChallenge Full(AuthSchemeDescriptor descriptor, string? metadataUrl, string? error) =>
        new(TokenOf(descriptor)) { Error = error, ResourceMetadata = metadataUrl, Scope = ScopeOf(descriptor) };

    private static string TokenOf(AuthSchemeDescriptor descriptor) =>
        descriptor.SecurityScheme.Scheme is { } written
            && !written.Equals(BearerToken, StringComparison.OrdinalIgnoreCase)
                ? written
                : BearerToken;

    private static string? ScopeOf(AuthSchemeDescriptor descriptor)
    {
        var scopes = McpResourceMetadataDocument.ScopesOf(descriptor).Distinct(StringComparer.Ordinal);
        var joined = string.Join(' ', scopes);
        return joined.Length == 0 ? null : joined;
    }
}
