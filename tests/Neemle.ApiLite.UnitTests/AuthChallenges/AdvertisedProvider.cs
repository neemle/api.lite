using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

internal sealed class AdvertisedProvider(AuthSchemeDescriptor descriptor, IAuthenticationProvider behaviour)
    : IAuthenticationProvider
{
    public string Name => descriptor.Name;

    public AuthSchemeDescriptor Descriptor => descriptor;

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
        behaviour.AuthenticateAsync(context, cancellationToken);

    internal static AuthSchemeDescriptor OAuth(string name, params string[] scopes) =>
        MetadataProviders.OAuth2(MetadataProviders.Metadata(scopes: scopes), name);

    internal static AdvertisedProvider Of(string name, FakeAuthStep step, params string[] scopes) =>
        new(OAuth(name, scopes), new FakeAuthenticationProvider(name, step));
}
