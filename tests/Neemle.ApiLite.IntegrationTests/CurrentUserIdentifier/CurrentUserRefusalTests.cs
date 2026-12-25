using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.AuthFixtures.DelegationFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class CurrentUserRefusalTests
{
    private const string Id = "3b2d1c0a-9f8e-4d7c-b6a5-948372615f0e";
    private const string ParcelArguments = "{\"parcelId\":\"" + Id + "\"}";

    [Theory(DisplayName = "[SEC][UC-031] a subject that is not a GUID is answered 400 where the current user is needed "
        + "as a GUID: nothing runs and no host check is asked")]
    [InlineData("me", false, "me:" + User)]
    [InlineData("gate/" + Id, false, "gate")]
    [InlineData("owner/" + Id, false, "owner")]
    [InlineData("doc/" + Id, false, "doc")]
    [InlineData("note/" + Id, false, "note")]
    [InlineData("plain", true, "plain")]
    public async Task A_guid_typed_site_answers_400(string path, bool actorScope, string ran)
    {
        await using var live = await CurrentUserHost.StartAsync(actorScope);

        var refused = await live.Get(path, Alice);
        var asked = live.HostChecks();
        var before = live.Ran().ToList();
        var anonymous = await live.Get(path, null);
        var served = await live.Get(path, User);

        Assert.Equal((400, CurrentUserRefusal.Body, "application/json"), refused);
        Assert.Empty(asked);
        Assert.Empty(before);
        Assert.Equal(401, anonymous.Status);
        Assert.Equal((200, "ran:" + ran), (served.Status, served.Body));
        string[] rows = actorScope ? ["actor:" + User, ran] : [ran];
        Assert.Equal(rows, live.Ran());
    }

    [Theory(DisplayName = "[SEC][UC-031] a delegated subject that is not a GUID is answered 400 by every [Authorize] "
        + "action of a host that binds ApiLiteActorEnter, and served where nothing needs the GUID")]
    [InlineData("auth0|abc", "plain")]
    [InlineData("108256789012345678901", "allowed")]
    public async Task The_actor_scope_needs_a_guid_of_a_delegated_subject(string subject, string path)
    {
        await using var scoped = await CurrentUserHost.StartAsync(actorScope: true, delegated: true);
        await using var unscoped = await CurrentUserHost.StartAsync(delegated: true);

        var refused = await scoped.Get(path, subject);
        var served = await unscoped.Get(path, subject);
        var entered = await scoped.Get(path, User);

        Assert.Equal((400, CurrentUserRefusal.Body, "application/json"), refused);
        Assert.Equal((200, "ran:" + path), (served.Status, served.Body));
        Assert.Equal(200, entered.Status);
        string[] rows = ["actor:" + User, path];
        Assert.Equal(rows, scoped.Ran());
        Assert.DoesNotContain(scoped.HostChecks(), check => check.Contains(subject, StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-031] an audited action whose record takes the actor files nothing for a subject "
        + "that is not a GUID, and files the denial of a GUID one as before")]
    [InlineData(Alice, 400, CurrentUserRefusal.Body, 0)]
    [InlineData(User, 403, "{\"error\":\"Forbidden\"}", 2)]
    public async Task The_audit_sees_no_invented_actor(string user, int status, string body, int checks)
    {
        await using var live = await CurrentUserHost.StartAsync();
        live.Granted = false;

        var answer = await live.Get("note/" + Id, user);

        Assert.Equal((status, body), (answer.Status, answer.Body));
        Assert.Equal(checks, live.HostChecks().Count);
        Assert.Empty(live.Ran());
    }

    [Theory(DisplayName = "[SEC][UC-031] an endpoint that needs no GUID user serves a subject that is not a GUID")]
    [InlineData("plain", "plain", "")]
    [InlineData("name", "name:" + Alice, "")]
    [InlineData("allowed", "allowed", Alice + "|p.read")]
    public async Task An_endpoint_without_a_guid_site_serves_the_subject(string path, string ran, string asked)
    {
        await using var live = await CurrentUserHost.StartAsync();

        var served = await live.Get(path, Alice);

        Assert.Equal((200, "ran:" + ran), (served.Status, served.Body));
        Assert.Equal(asked, string.Join(",", live.HostChecks()));
    }

    [Theory(DisplayName = "[SEC][UC-031] an MCP tool that needs a user answers a subject that is not a GUID with the "
        + "bad-request tool error and runs nothing")]
    [InlineData("who.mine", "{}", "mine:" + User)]
    [InlineData("who.parcel", ParcelArguments, "parcel")]
    public async Task A_tool_answers_the_bad_request_error(string tool, string arguments, string ran)
    {
        await using var live = await CurrentUserHost.StartAsync();

        var refused = await live.Tool(tool, arguments, Alice);
        var asked = live.HostChecks();
        var before = live.Ran().ToList();
        var anonymous = await live.Tool(tool, arguments, null);
        var served = await live.Tool(tool, arguments, User);

        using var answer = JsonDocument.Parse(refused.Body);
        var result = answer.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean(), refused.Body);
        Assert.Equal(CurrentUserRefusal.Text, result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("validation", result.GetProperty("structuredContent").GetProperty("kind").GetString());
        Assert.DoesNotContain(Alice, refused.Body);
        Assert.Empty(asked);
        Assert.Empty(before);
        Assert.Equal(401, anonymous.Status);
        Assert.Contains("row:" + ran, served.Body);
        Assert.Equal([ran], live.Ran());
    }
}
