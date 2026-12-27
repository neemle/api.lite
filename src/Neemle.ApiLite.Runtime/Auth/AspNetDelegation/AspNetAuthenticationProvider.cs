using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite;

/// <summary>
/// A provider that delegates to an ASP.NET authentication scheme the host registered, and maps the principal the
/// scheme's handler authenticated to an <see cref="AuthPrincipal"/>. Signature, expiry, issuer and audience
/// validation are the handler's.
/// </summary>
/// <remarks>
/// <para>
/// Subject. The subject is mapped as the handler gave it. An MCP tool that needs a user parses it as a GUID, so a
/// caller with any other subject is refused there with a bad-request tool error before anything runs and without
/// asking <c>IAuthorizer</c>. On REST, in a host that binds no <c>ApiLiteActorEnter</c>, an action guarded only by
/// <c>[Authorize]</c> or <c>[RequirePermission]</c> serves that caller and <c>IAuthorizer</c> is asked about the
/// subject text as sent. Where <c>ApiLiteActorEnter</c> is bound, every authenticated endpoint needs a GUID subject,
/// for the actor scope takes one. A GUID-typed
/// <c>[CurrentUser]</c> and the model gates on REST need a GUID subject too, as do a route ownership hook and an
/// audit record that takes the actor. An endpoint that needs the current user as a GUID answers 400 to any other
/// subject. A host whose identity provider issues other subjects points
/// <see cref="AspNetDelegationOptions.SubjectClaim"/> at a claim holding the user's GUID.
/// </para>
/// <para>
/// Default scheme. If the delegated scheme is ASP.NET's default authenticate scheme (named as the default, or the only
/// registered scheme while the automatic default is not disabled) and the authentication middleware is in the
/// pipeline, ASP.NET calls the handler before this library does. A handler that throws then ends the request with the
/// host's error handling (500 by default), not 401; <c>ProviderTimeout</c> does not bound that call, so a slow handler
/// delays the request and a late success is accepted. The same limit applies when the default authenticate scheme
/// forwards to the delegated scheme, or the delegated scheme forwards to the default, whether directly or
/// through a chain of forwards, and when both forward to a third scheme. To avoid it, do not make the
/// delegated scheme the default authenticate scheme, and let no forwarding, direct or chained, lead the two to
/// the same handler.
/// </para>
/// <para>
/// Blocking. On a scheme that ASP.NET does not run before this library (not the default authenticate scheme, and with
/// no forwarding that leads it and the default to the same handler), a handler that blocks its thread is not
/// interrupted by <c>ProviderTimeout</c>: the request is held for as long as the handler blocks, and a result it gives
/// at or after the bound is then refused with 401.
/// </para>
/// </remarks>
public sealed class AspNetAuthenticationProvider : IAuthenticationProvider
{
    private readonly AspNetDelegationOptions options;
    private readonly CredentialKind credentialKind;

    public AspNetAuthenticationProvider(
        string schemeName, AuthSchemeDescriptor descriptor, AspNetDelegationOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(schemeName);
        ArgumentNullException.ThrowIfNull(descriptor);
        SchemeName = schemeName;
        Descriptor = descriptor;
        this.options = options ?? new AspNetDelegationOptions();
        credentialKind = KindOf(descriptor.SecurityScheme);
    }

    public string SchemeName { get; }

    public string Name => Descriptor.Name;

    public AuthSchemeDescriptor Descriptor { get; }

    public async Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = await context.AuthenticateAsync(SchemeName);
        if (result.None) return AuthResult.Anonymous();
        return result is { Succeeded: true, Principal: { Identity.IsAuthenticated: true } principal }
            ? DelegatedPrincipal.Map(principal, Name, credentialKind, options)
            : AuthResult.Failed();
    }

    private static CredentialKind KindOf(OpenApiSecuritySchemeObject scheme) => scheme switch
    {
        { Kind: AuthSchemeKind.ApiKey, Location: AuthParameterLocation.Cookie } => CredentialKind.Session,
        { Kind: AuthSchemeKind.ApiKey } => CredentialKind.ApiKey,
        _ when string.Equals(scheme.Scheme, "basic", StringComparison.OrdinalIgnoreCase) => CredentialKind.Basic,
        _ => CredentialKind.Bearer,
    };
}
