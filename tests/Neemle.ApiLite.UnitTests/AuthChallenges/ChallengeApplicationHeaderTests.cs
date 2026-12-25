using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ChallengeHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChallengeApplicationHeaderTests
{
    private const string Written = "AppScheme realm=\"login\"";

    private static void Write(HttpContext context) => context.Response.Headers.WWWAuthenticate = Written;

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC3] a WWW-Authenticate the application wrote is kept: no default "
        + "challenge replaces it")]
    [InlineData(Rest, "anonymous")]
    [InlineData(Rest, "failed")]
    [InlineData(Mcp, "failed")]
    [InlineData(Rest, "throws")]
    [InlineData(Mcp, "throws")]
    public async Task The_applications_header_is_kept(string surface, string how)
    {
        var provider = how == "anonymous"
            ? Advertised("first", FakeAuthStep.Anonymous())
            : Behaving(ScriptedProvider.Failing(how));
        var host = ChallengeHost.Start(surface, provider);

        var reply = await Ask(host, surface, prepare: Write);

        Assert.Equal(401, reply.Status);
        Assert.Equal(Written, reply.Challenge);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] a provider's own challenge is still written over an earlier "
        + "header, as before this leaf")]
    [InlineData(Rest)]
    [InlineData(Mcp)]
    public async Task The_providers_own_challenge_is_written(string surface)
    {
        var own = new AuthChallenge("Bearer") { Realm = "app" };
        var host = ChallengeHost.Start(surface, Advertised("first", FakeAuthStep.Challenge(own)));

        var reply = await Ask(host, surface, prepare: Write);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer realm=\"app\"", reply.Challenge);
    }
}
