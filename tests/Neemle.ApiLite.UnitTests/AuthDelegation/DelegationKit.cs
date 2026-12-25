using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;

namespace Neemle.ApiLite.Tests;

internal static class DelegationKit
{
    internal const string Decoy = "decoy";
    internal const string Protected = "/api/v1/delegation/protected";

    internal static IServiceCollection Services(FakeSchemeScripts scripts) =>
        scripts.AddTo(new ServiceCollection().AddLogging(), Jwt, Decoy);

    internal static async Task<AuthResult> Authenticate(IAuthenticationProvider provider, IServiceCollection services)
    {
        await using var root = services.BuildServiceProvider();
        return await Ask(root, provider);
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

    internal static FakeAuthenticationProvider Authenticating(string name, string subject) =>
        new(name, FakeAuthStep.Authenticated(new AuthPrincipal(subject, name, CredentialKind.Bearer)));

    internal static async Task<ChainReply> Send(ChainHost host, string path, string method = "GET", string body = "")
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await host.Send(
            path, method, "application/json", body, context => context.RequestServices = scope.ServiceProvider);
    }

    internal static Task<LoopbackMcpHost> Serve(
        Action<IServiceCollection> services, Action<ApiLiteOptions> options, ChainHost action) =>
        LoopbackMcpHost.StartAsync(
            registrations =>
            {
                services(registrations);
                registrations.AddApiLite(options);
            },
            app => ProviderHarness.Isolated(() =>
            {
                ApiLiteRegistry.Register(Module(action));
                app.MapApiLite();
            }));

    private static ApiLiteModule Module(ChainHost action) => new(
        "DelegationAsm",
        app => app.MapGet(Protected, new RequestDelegate(action.ProtectedAction)),
        "\"/p\":{}", "\"S\":{}", [new ApiLiteRequirement(typeof(IAuthenticator), "Delegation.Protected")]);
}
