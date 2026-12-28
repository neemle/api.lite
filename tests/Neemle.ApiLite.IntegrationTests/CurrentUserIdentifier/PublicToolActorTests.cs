using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(CurrentUserHost))]
[Trait("Layer", "Integration")]
public sealed class PublicToolActorTests
{
    private const string NoUser = "00000000-0000-0000-0000-000000000000";
    private const string ItemArguments = "{\"itemId\":\"3b2d1c0a-9f8e-4d7c-b6a5-948372615f0e\"}";

    [Theory(DisplayName = "[SEC][UC-010] a public tool serves a caller with no GUID user and opens no actor scope for "
        + "it, and scopes a GUID one")]
    [InlineData(null)]
    [InlineData(Alice)]
    [InlineData(NoUser)]
    public async Task A_caller_without_a_guid_user_gets_no_scope(string? subject)
    {
        await using var live = await CurrentUserHost.StartAsync(actorScope: true, delegated: true);

        var served = await live.Tool("open.read", "{}", subject);
        var unscoped = live.Ran().ToList();
        live.Ran().Clear();
        await live.Tool("open.read", "{}", User);

        Assert.Contains("\"text\":\"written\"", served.Body);
        Assert.Equal(["read"], unscoped);
        Assert.Equal(["actor:" + User, "read"], live.Ran());
    }

    [Theory(DisplayName = "[SEC][UC-010] a public tool that records the actor answers a subject that is not a GUID "
        + "with the bad-request tool error, runs nothing and files only the library's refusal, and records an anonymous "
        + "caller as no user")]
    [InlineData("open.write", "{}", "write", "audit:")]
    [InlineData("open.refused", ItemArguments, "refused", "denial:")]
    public async Task A_recording_tool_invents_no_actor(string tool, string arguments, string ran, string record)
    {
        await using var live = await CurrentUserHost.StartAsync(actorScope: true, delegated: true);

        var refused = await live.Tool(tool, arguments, Alice);
        var asked = live.HostChecks();
        var before = live.Ran().ToList();
        await live.Tool(tool, arguments, null);
        var anonymous = live.Ran().ToList();
        live.Ran().Clear();
        await live.Tool(tool, arguments, User);

        CurrentUserRefusal.IsToolError(refused.Body);
        Assert.DoesNotContain(Alice, refused.Body);
        // The one call is the declared denial audit, handed the library's refusal with no actor (APIL-137).
        Assert.Equal(["Record:" + NoUser], asked);
        Assert.Empty(before);
        Assert.Equal([ran, record + NoUser], anonymous);
        Assert.Equal(["actor:" + User, ran, record + User], live.Ran());
    }

    [Fact(DisplayName = "[SEC][UC-010] a public tool called by a host's own endpoint with a GUID user for a subject "
        + "that is not a GUID runs and records that user")]
    public async Task An_own_endpoint_user_is_the_actor()
    {
        await using var live = await CurrentUserHost.StartAsync(actorScope: true, delegated: true);

        var served = await live.OwnEndpoint("open.write", "auth0|abc", Guid.Parse(User));

        Assert.Contains("\"text\":\"written\"", served);
        Assert.Equal(["actor:" + User, "write", "audit:" + User], live.Ran());
    }

    [Fact(DisplayName = "[SEC][UC-031] a private tool called by a host's own endpoint answers a subject that is not a "
        + "GUID as a bad request when no GUID user is passed, and runs for the GUID user that is")]
    public async Task An_own_endpoint_private_tool_follows_the_passed_user()
    {
        await using var live = await CurrentUserHost.StartAsync(actorScope: true, delegated: true);

        var refused = await live.OwnEndpoint("who.mine", "auth0|abc", Guid.Empty);
        var asked = live.HostChecks();
        var before = live.Ran().ToList();
        await live.OwnEndpoint("who.mine", "auth0|abc", Guid.Parse(User));

        CurrentUserRefusal.IsToolError(refused);
        // The one call is the declared denial audit, handed the library's refusal with no actor (APIL-137).
        Assert.Equal(["Record:" + NoUser], asked);
        Assert.Empty(before);
        Assert.Equal(["actor:" + User, "mine:" + User], live.Ran());
    }
}
