using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class DelegationKit
{
    internal const string Jwt = "jwt";
    internal const string Oidc = "oidc";
    internal const string Decoy = "decoy";
    internal const string User = "7f0f3c2e-8a52-4d0b-9c55-2b1a6d0e4f11";
    internal const string Other = "1c9b4e70-2d15-4f8a-bb0e-93a7c5d2f604";
    internal const string Protected = "/api/v1/delegation/protected";

    internal static AuthSchemeDescriptor Bearer(string name = "jwtBearer") =>
        new(name, OpenApiSecuritySchemeObject.Http("bearer"));

    internal static AspNetAuthenticationProvider Provider(
        string scheme = Jwt, AspNetDelegationOptions? options = null, string name = "jwtBearer") =>
        new(scheme, Bearer(name), options);

    internal static IServiceCollection Services(FakeSchemeScripts scripts) =>
        scripts.AddTo(new ServiceCollection().AddLogging(), Jwt, Decoy);

    internal static async Task<AuthResult> Authenticate(IAuthenticationProvider provider, IServiceCollection services)
    {
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        return await provider.AuthenticateAsync(context, CancellationToken.None);
    }

    internal static Task<AuthResult> Answered(AuthenticateResult answer, AspNetDelegationOptions? options = null) =>
        Authenticate(Provider(options: options), Services(new FakeSchemeScripts().On(Jwt, answer)));

    internal static Task<AuthResult> Claimed(params (string Type, string Value)[] claims) =>
        Answered(FakeSchemeScripts.Success(Jwt, claims));

    internal static AuthPrincipal PrincipalOf(AuthResult result)
    {
        Assert.Equal(AuthResultKind.Authenticated, result.Kind);
        return result.Principal!;
    }

    internal static void Refused(AuthResult result)
    {
        Assert.Equal(AuthResultKind.Failed, result.Kind);
        Assert.Null(result.Principal);
        Assert.Null(result.ChallengeToSend);
    }

    internal static Task<LoopbackMcpHost> Serve(
        Action<IServiceCollection> services, Action<ApiLiteOptions> options, Action ran) =>
        LoopbackMcpHost.StartAsync(
            registrations =>
            {
                services(registrations);
                registrations.AddApiLite(options);
            },
            app => ProviderHarness.Isolated(() =>
            {
                ApiLiteRegistry.Register(Module(ran));
                app.MapApiLite();
            }));

    private static ApiLiteModule Module(Action ran) => new(
        "DelegationAsm",
        app => app.MapGet(Protected, new RequestDelegate(context => Guarded(context, ran))),
        "\"/p\":{}", "\"S\":{}", [new ApiLiteRequirement(typeof(IAuthenticator), "Delegation.Protected")]);

    private static async Task Guarded(HttpContext context, Action ran)
    {
        var user = context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context);
        if (user is null)
        {
            await ApiHelpers.Unauthorized().ExecuteAsync(context);
            return;
        }

        ran();
        await Results.Text("ran:" + user, "text/plain").ExecuteAsync(context);
    }
}
