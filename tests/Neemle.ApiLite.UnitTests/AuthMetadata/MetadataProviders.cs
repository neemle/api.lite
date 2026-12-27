using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal static class MetadataProviders
{
    internal static IReadOnlyDictionary<string, string> Scopes(params string[] names) =>
        names.ToDictionary(name => name, name => "the scope " + name, StringComparer.Ordinal);

    internal static OAuthFlow Client(params string[] scopes) =>
        new(OAuthFlowKind.ClientCredentials, null, "https://as.example/token", Scopes(scopes));

    internal static ResourceMetadata Metadata(string[]? servers = null, string[]? scopes = null) =>
        new() { AuthorizationServers = servers ?? [], ScopesSupported = scopes ?? [] };

    internal static AuthSchemeDescriptor Bearer(ResourceMetadata? metadata = null, string name = "bearer") =>
        new(name, OpenApiSecuritySchemeObject.Http("bearer")) { ResourceMetadata = metadata };

    internal static AuthSchemeDescriptor ApiKey(ResourceMetadata? metadata = null) =>
        new("apiKey", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"))
        {
            ResourceMetadata = metadata,
        };

    internal static AuthSchemeDescriptor OAuth2(
        ResourceMetadata? metadata = null, string name = "oauth2", params OAuthFlow[] flows) =>
        new(name, OpenApiSecuritySchemeObject.OAuth2(flows.Length == 0 ? [Client()] : flows))
        {
            ResourceMetadata = metadata,
        };

    internal static AuthSchemeDescriptor OpenId(string url = "https://as.example/openid") =>
        new("openId", OpenApiSecuritySchemeObject.OpenIdConnect(url));

    internal static Described Provider(AuthSchemeDescriptor descriptor) => new(descriptor);

    internal sealed class Described(AuthSchemeDescriptor descriptor, IAuthenticationProvider? behaviour = null)
        : IAuthenticationProvider
    {
        private int calls;

        public string Name => descriptor.Name;

        public AuthSchemeDescriptor Descriptor => descriptor;

        public int Calls => Volatile.Read(ref calls);

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            return behaviour?.AuthenticateAsync(context, cancellationToken) ?? Task.FromResult(AuthResult.Failed());
        }
    }
}
