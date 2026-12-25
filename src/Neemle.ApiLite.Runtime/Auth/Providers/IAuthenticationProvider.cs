namespace Neemle.ApiLite;

public interface IAuthenticationProvider
{
    string Name { get; }

    AuthSchemeDescriptor Descriptor { get; }

    // The principal of an authenticated result names this provider: its Scheme is this Name. An action restricted with
    // [Authorize(Scheme = ...)] judges the Scheme, on REST and on MCP, so another name there is refused.
    Task<AuthResult> AuthenticateAsync(Microsoft.AspNetCore.Http.HttpContext context, CancellationToken cancellationToken);
}
