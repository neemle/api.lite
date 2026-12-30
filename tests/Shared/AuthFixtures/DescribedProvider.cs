using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// A provider with a given descriptor, named as the descriptor is, and one fixed answer.
internal sealed class DescribedProvider(AuthSchemeDescriptor descriptor, AuthResult answer) : IAuthenticationProvider
{
    public string Name => descriptor.Name;

    public AuthSchemeDescriptor Descriptor => descriptor;

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
        Task.FromResult(answer);
}
