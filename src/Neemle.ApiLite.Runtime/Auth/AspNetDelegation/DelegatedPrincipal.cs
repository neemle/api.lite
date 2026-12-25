using System.Security.Claims;

namespace Neemle.ApiLite;

internal static class DelegatedPrincipal
{
    internal static AuthResult Map(
        ClaimsPrincipal source, string scheme, CredentialKind kind, AspNetDelegationOptions options)
    {
        var claims = source.Identities.Where(i => i.IsAuthenticated).SelectMany(i => i.Claims).ToArray();
        var subject = DelegatedClaimValues.SubjectOf(claims, options.SubjectClaim);
        if (string.IsNullOrWhiteSpace(subject)) return AuthResult.Failed();
        if (DelegatedClaimValues.ScopesOf(claims) is not { } scopes) return AuthResult.Failed();
        if (DelegatedClaimValues.AudiencesOf(claims) is not { } audiences) return AuthResult.Failed();
        return AuthResult.Authenticated(new AuthPrincipal(subject, scheme, kind)
        {
            Scopes = scopes,
            Audiences = audiences,
            Claims = DelegatedClaimValues.Allowed(claims, options.Claims),
        });
    }
}
