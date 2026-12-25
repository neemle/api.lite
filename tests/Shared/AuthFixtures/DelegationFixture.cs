using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests.AuthFixtures;

internal static class DelegationFixture
{
    internal const string Jwt = "jwt";
    internal const string Oidc = "oidc";
    internal const string User = "7f0f3c2e-8a52-4d0b-9c55-2b1a6d0e4f11";
    internal const string Other = "1c9b4e70-2d15-4f8a-bb0e-93a7c5d2f604";
    internal const string Alice = "alice@example.com";
    internal const string MappedScope = "http://schemas.microsoft.com/identity/claims/scope";

    internal static AuthSchemeDescriptor Bearer(string name = "jwtBearer") =>
        new(name, OpenApiSecuritySchemeObject.Http("bearer"));

    internal static AuthSchemeDescriptor OpenId() =>
        new("oidc", OpenApiSecuritySchemeObject.OpenIdConnect("https://id.example.com/.well-known/oidc"));

    internal static OpenApiSecuritySchemeObject ClientCredentials(Dictionary<string, string> scopes) =>
        OpenApiSecuritySchemeObject.OAuth2(
            [new OAuthFlow(OAuthFlowKind.ClientCredentials, null, "https://id.example.com/token", scopes)]);

    internal static AspNetAuthenticationProvider Provider(
        string scheme = Jwt, string name = "jwtBearer", AspNetDelegationOptions? options = null) =>
        new(scheme, Bearer(name), options);

    internal static async Task<AuthResult> Ask(
        IServiceProvider services, IAuthenticationProvider provider, string? token = null)
    {
        await using var scope = services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        if (token is not null) context.Request.Headers.Authorization = "Bearer " + token;
        return await provider.AuthenticateAsync(context, CancellationToken.None);
    }
}
