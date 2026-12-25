using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ChallengeHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChallengeEraTests
{
    private static ChainHost Answering(FakeAuthStep step) =>
        ChallengeHost.Start(Mcp, AdvertisedProvider.Of("oauth2", step));

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] [APIL-140 AC7] a rejected credential on POST /mcp answers "
        + "401 with the exact challenge in both eras, a forged Host header changing nothing")]
    [InlineData(Legacy, false)]
    [InlineData(ModernEra, false)]
    [InlineData(Legacy, true)]
    [InlineData(ModernEra, true)]
    public async Task A_rejected_credential_is_challenged(string era, bool forged)
    {
        var host = Answering(FakeAuthStep.Failed());

        var reply = await Ask(host, Mcp, era, context =>
        {
            if (!forged) return;
            context.Request.Host = new("evil.example");
            context.Request.Headers["X-Forwarded-Host"] = "evil.example";
        });

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer error=\"invalid_token\", " + MetadataParameter, reply.Challenge);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] an anonymous POST /mcp is served as before, with no 401 and no "
        + "header, in both eras")]
    [InlineData(Legacy)]
    [InlineData(ModernEra)]
    public async Task An_anonymous_caller_is_served(string era)
    {
        var host = Answering(FakeAuthStep.Anonymous());

        var reply = await Ask(host, Mcp, era);

        Assert.Equal(200, reply.Status);
        Assert.Null(reply.Challenge);
    }
}
