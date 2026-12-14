using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

// The host's registered IAuthenticator as the provider "bearer" (http/bearer). It adds no challenge: the wrapper only
// authenticates, so a refusal is the 401 the host always answered. It reads the authenticator through the request's
// holder and never from the container. It is fail-closed: no user, a blank user, no holder and a throw (which the walk
// turns into Failed) are all a refusal, never an anonymous caller.
internal sealed class LegacyBearerProvider : IAuthenticationProvider
{
    public string Name => LegacyAuthenticatorHolder.Scheme;

    public AuthSchemeDescriptor Descriptor { get; } =
        new(LegacyAuthenticatorHolder.Scheme, OpenApiSecuritySchemeObject.Http(LegacyAuthenticatorHolder.Scheme));

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var userId = LegacyAuthenticatorHolder.Of(context)?.Authenticate(context);
        return Task.FromResult(
            LegacyAuthenticatorHolder.PrincipalOf(userId) is { } principal ? AuthResult.Authenticated(principal) : AuthResult.Failed());
    }
}
