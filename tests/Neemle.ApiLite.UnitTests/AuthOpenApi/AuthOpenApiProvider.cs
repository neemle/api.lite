using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class AuthOpenApiProvider(string name, OpenApiSecuritySchemeObject scheme) : IAuthenticationProvider
{
    public string Name { get; } = name;

    public AuthSchemeDescriptor Descriptor { get; } = new("descriptor-name", scheme);

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
        Task.FromResult(AuthResult.Anonymous());
}
