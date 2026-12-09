using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed class StubProvider(string? name) : IAuthenticationProvider
{
    public string Name { get; } = name!;

    public AuthSchemeDescriptor Descriptor { get; } = new("stub", OpenApiSecuritySchemeObject.Http("bearer"));

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
        Task.FromResult(AuthResult.Anonymous());
}
