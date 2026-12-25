using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ChallengeHost;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ChallengeTableTests
{
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    private static AdvertisedProvider Passes(string name, params string[] scopes) =>
        AdvertisedProvider.Of(name, FakeAuthStep.Anonymous(), scopes);

    [Fact(DisplayName = "[SEC][UC-032] [APIL-140 AC3] REST with no credential answers 401 with the challenge of the "
        + "list's first provider that has one, without resource_metadata")]
    public async Task Rest_missing_names_the_first_challenging_provider()
    {
        var host = ChallengeHost.Start(
            Rest, new FakeAuthenticationProvider("plain"), Passes("first", "read"), Passes("second", "write"));

        var reply = await Ask(host, Rest);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer scope=\"read\"", reply.Challenge);
        Assert.Equal("{\"error\":\"Unauthorized\"}", reply.Body);
        Assert.Equal(0, host.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC3] a rejected credential answers 401 with the challenge of the "
        + "provider that rejected it and error=invalid_token; MCP carries resource_metadata, REST does not")]
    [InlineData(Rest, "Bearer error=\"invalid_token\", scope=\"write\"")]
    [InlineData(Mcp, "Bearer error=\"invalid_token\", " + MetadataParameter + ", scope=\"write\"")]
    public async Task Rejected_names_the_provider_that_rejected(string surface, string expected)
    {
        var host = ChallengeHost.Start(
            surface, Passes("first", "read"), AdvertisedProvider.Of("second", FakeAuthStep.Failed(), "write"));

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Equal(expected, reply.Challenge);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC3] a provider that throws, faults, answers null or an undefined "
        + "kind answers 401 with its scheme token only")]
    [InlineData(Rest, "throw")]
    [InlineData(Mcp, "throw")]
    [InlineData(Rest, "fault")]
    [InlineData(Mcp, "fault")]
    [InlineData(Rest, "null")]
    [InlineData(Mcp, "null")]
    [InlineData(Rest, "undefined")]
    [InlineData(Mcp, "undefined")]
    public async Task Broken_names_the_token_only(string surface, string kind)
    {
        IAuthenticationProvider behaviour = kind switch
        {
            "throw" => new FakeAuthenticationProvider("a", FakeAuthStep.Throw(new InvalidOperationException("no"))),
            "fault" => new FakeAuthenticationProvider("a", FakeAuthStep.Fault(new InvalidOperationException("no"))),
            "null" => ScriptedProvider.NoAnswer(),
            _ => ScriptedProvider.Undefined(),
        };
        var host = ChallengeHost.Start(
            surface, new AdvertisedProvider(AdvertisedProvider.OAuth("first", "read"), behaviour));

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer", reply.Challenge);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC3] a provider cut off at the time bound answers 401 with its "
        + "scheme token only", Timeout = 20000)]
    [InlineData(Rest)]
    [InlineData(Mcp)]
    public async Task Timed_out_names_the_token_only(string surface)
    {
        var time = new ManualTimeProvider();
        var deaf = ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>());
        var host = ChallengeHost.Start(
            surface, time, new AdvertisedProvider(AdvertisedProvider.OAuth("first", "read"), deaf));

        var (request, context) = await Begin(host, surface);
        time.Advance(Bound);
        await request;

        var reply = new ChainReply(context);
        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer", reply.Challenge);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC3] an answer that arrives past the bound, with no timer fired, "
        + "answers 401 with the scheme token only, never the rejected row")]
    [InlineData(Rest)]
    [InlineData(Mcp)]
    public async Task An_overrun_answer_names_the_token_only(string surface)
    {
        var time = new SplitTimeProvider();
        var late = new ScriptedProvider("late", _ =>
        {
            time.PassTimestamp(Bound);
            return Task.FromResult<AuthResult?>(AuthResult.Failed());
        });
        var host = ChallengeHost.Start(
            surface, time, new AdvertisedProvider(AdvertisedProvider.OAuth("first", "read"), late));

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer", reply.Challenge);
    }

    [Theory(DisplayName = "[SEC][UC-033] [APIL-140 AC3] a rejecting or throwing provider without a default challenge "
        + "gives no header, even behind a provider that has one")]
    [InlineData(Rest, false)]
    [InlineData(Mcp, false)]
    [InlineData(Rest, true)]
    [InlineData(Mcp, true)]
    public async Task A_provider_without_a_default_gives_no_header(string surface, bool throws)
    {
        var plain = new FakeAuthenticationProvider(
            "plain", throws ? FakeAuthStep.Throw(new InvalidOperationException("no")) : FakeAuthStep.Failed());
        var host = ChallengeHost.Start(surface, Passes("first"), plain);

        var reply = await Ask(host, surface);

        Assert.Equal(401, reply.Status);
        Assert.Null(reply.Challenge);
        Assert.Equal(1, plain.Calls);
    }

    [Theory(DisplayName = "[SEC][UC-032] [APIL-140 AC1] a provider's own challenge is written verbatim in place of the "
        + "default one, on REST and on MCP in both eras")]
    [InlineData(Rest, Legacy)]
    [InlineData(Mcp, Legacy)]
    [InlineData(Mcp, ModernEra)]
    public async Task The_providers_own_challenge_is_verbatim(string surface, string era)
    {
        var own = new AuthChallenge("Bearer") { Realm = "app", Scope = "offline_access" };
        var host = ChallengeHost.Start(
            surface, AdvertisedProvider.Of("first", FakeAuthStep.Challenge(own), "read"));

        var reply = await Ask(host, surface, era);

        Assert.Equal(401, reply.Status);
        Assert.Equal("Bearer realm=\"app\", scope=\"offline_access\"", reply.Challenge);
    }
}
