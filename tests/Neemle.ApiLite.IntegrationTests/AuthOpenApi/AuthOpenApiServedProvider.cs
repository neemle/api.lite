using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class AuthOpenApiServedProvider(string name, OpenApiSecuritySchemeObject scheme)
    : IAuthenticationProvider
{
    public string Name { get; } = name;

    public AuthSchemeDescriptor Descriptor { get; } = new(name, scheme);

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
        Task.FromResult(AuthResult.Anonymous());
}
