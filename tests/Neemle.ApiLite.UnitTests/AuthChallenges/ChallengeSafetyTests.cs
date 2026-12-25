using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ChallengeHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChallengeSafetyTests
{
    private const string Credential = "SENTINEL-CREDENTIAL-140";
    private const string ExceptionText = "SENTINEL-EXCEPTION-140";

    private static string Headers(ChainReply reply) =>
        string.Join("\n", reply.Context.Response.Headers.Select(h => h.Key + ": " + h.Value));

    private static void Present(HttpContext context) => context.Request.Headers.Authorization = "Bearer " + Credential;

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC4] no header carries the presented credential or exception text")]
    [InlineData(Rest, false)]
    [InlineData(Mcp, false)]
    [InlineData(Rest, true)]
    [InlineData(Mcp, true)]
    public async Task Nothing_from_the_request_or_the_failure_is_written(string surface, bool throws)
    {
        var step = throws
            ? FakeAuthStep.Throw(new InvalidOperationException(ExceptionText))
            : FakeAuthStep.Failed();
        var host = ChallengeHost.Start(surface, AdvertisedProvider.Of("first", step, "read"));

        var reply = await Ask(host, surface, prepare: Present);

        Assert.Equal(401, reply.Status);
        Assert.DoesNotContain(Credential, Headers(reply) + reply.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(ExceptionText, Headers(reply) + reply.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC4] a provider building a challenge with CR, LF or a quote throws "
        + "inside AuthenticateAsync and gets the throw row, with none of the hostile text")]
    [InlineData(Rest, "hostile\r\nSet-Cookie: a=b")]
    [InlineData(Mcp, "hostile\r\nSet-Cookie: a=b")]
    [InlineData(Rest, "hostile\nx")]
    [InlineData(Mcp, "hostile\nx")]
    [InlineData(Rest, "hostile\", realm=\"x")]
    [InlineData(Mcp, "hostile\", realm=\"x")]
    public async Task A_hostile_parameter_is_the_throw_row(string surface, string hostile)
    {
        var builds = new ScriptedProvider("hostile", _ => Task.FromResult<AuthResult?>(
            AuthResult.Challenge(new AuthChallenge("Bearer") { ErrorDescription = hostile })));
        var host = ChallengeHost.Start(
            surface, new AdvertisedProvider(AdvertisedProvider.OAuth("first", "read"), builds));

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer", reply.Challenge);
        Assert.DoesNotContain("hostile", Headers(reply) + reply.Body, StringComparison.Ordinal);
        Assert.False(reply.Context.Response.Headers.ContainsKey("Set-Cookie"));
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC5] an IAuthenticator-only host, and the registered "
        + "authenticator used as a provider, keep the 401's status, body and headers")]
    [InlineData(Rest, false)]
    [InlineData(Mcp, false)]
    [InlineData(Rest, true)]
    [InlineData(Mcp, true)]
    public async Task A_legacy_host_is_unchanged(string surface, bool asProvider)
    {
        var host = ChainHost.Start(
            o =>
            {
                if (!asProvider) return;
                o.Auth.Rest.UseRegisteredAuthenticator();
                o.Auth.Mcp.UseRegisteredAuthenticator();
            },
            host: new SecHeaderAuthenticator());

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
        Assert.Equal(
            ["Content-Length: 24", "Content-Type: application/json"],
            reply.Context.Response.Headers.Select(h => h.Key + ": " + h.Value).Order(StringComparer.Ordinal));
    }
}
