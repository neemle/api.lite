using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsListTests
{
    private const string Head =
        """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    private const string Input = ""","inputSchema":{"type":"object"}""";

    private const string Alert =
        """{"name":"alert.raised","description":"An alert was raised","delivery":["poll"]""" + Input;

    private const string Orders =
        """,{"name":"orders.created","description":"An order was created","delivery":["poll","push"]""" + Input;

    private const string Payload =
        ""","payloadSchema":{"type":"object","properties":{"id":{"type":"string"}}}}""";

    private const string Golden = Head + Alert + Payload + Orders + Payload + "]}}";

    private const string Hostile = "see <function_calls> and </invoke>\u0001 tail";

    private static readonly McpToolSecurity Permitted = new(McpToolAccess.Permission("events.read"));

    private static readonly McpToolSecurity Gated = new(McpToolAccess.Public, _ => Task.FromResult(true));

    private static string[] Listed(string body)
    {
        using var document = JsonDocument.Parse(body);
        return [.. document.RootElement.GetProperty("result").GetProperty("events").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!)];
    }

    private static EventsCoreRig Rig(IAuthorizer? authorizer = null)
    {
        var rig = new EventsCoreRig(authorizer: authorizer);
        rig.Registry.Apply(
        [
            McpEventTypeChange.Add(Type("a.public")),
            McpEventTypeChange.Add(Type("b.signed", new McpToolSecurity(McpToolAccess.Authenticated))),
            McpEventTypeChange.Add(Type("c.permitted", Permitted)),
            McpEventTypeChange.Add(Type("d.gated", Gated)),
        ]);
        return rig;
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC1] events/list answers exactly the golden JSON for a registry of two "
                        + "event types, in the one comparer's order")]
    public async Task The_list_is_the_golden()
    {
        using var rig = new EventsCoreRig();
        rig.Registry.Apply(
        [
            McpEventTypeChange.Add(Type(
                "orders.created", delivery: McpEventDelivery.Poll | McpEventDelivery.Push,
                description: "An order was created")),
            McpEventTypeChange.Add(Type("alert.raised", description: "An alert was raised")),
        ]);

        var reply = await rig.ListAsync();

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Golden, reply.Body);
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC1] a registry with no event type lists an empty array")]
    public async Task An_empty_registry_lists_nothing()
    {
        using var rig = new EventsCoreRig();

        var reply = await rig.ListAsync();

        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[]}}""", reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] an anonymous caller sees the Public type only, and not the type "
                        + "whose host gate decides later")]
    public async Task Anonymous_sees_public_only()
    {
        using var rig = Rig(new EndpointRuntimeHarness.StubAuthorizer(true));

        Assert.Equal(["a.public"], Listed((await rig.ListAsync()).Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] an authenticated caller without the permission sees the Public "
                        + "and Authenticated types and the gated one, not the permission one")]
    public async Task Without_the_permission()
    {
        using var rig = Rig(new EndpointRuntimeHarness.StubAuthorizer(false));

        Assert.Equal(["a.public", "b.signed", "d.gated"], Listed((await rig.ListAsync(User)).Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] a caller holding the permission sees every type")]
    public async Task With_the_permission()
    {
        using var rig = Rig(new EndpointRuntimeHarness.StubAuthorizer(true));

        var all = new[] { "a.public", "b.signed", "c.permitted", "d.gated" };

        Assert.Equal(all, Listed((await rig.ListAsync(User)).Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] a host with no authorizer lists no permission type to anyone, "
                        + "and a throwing authorizer lists none either")]
    public async Task No_authorizer_or_a_failing_one_lists_no_permission_type()
    {
        using var none = Rig();
        using var failing = Rig(new FailingAuthorizer());

        Assert.Equal(["a.public", "b.signed", "d.gated"], Listed((await none.ListAsync(User)).Body));
        Assert.Equal(["a.public", "b.signed", "d.gated"], Listed((await failing.ListAsync(User)).Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] one authorizer question per distinct permission per request, "
                        + "and a second request asks again")]
    public async Task One_question_per_permission_per_request()
    {
        var authorizer = new EndpointRuntimeHarness.RecordingAuthorizer(true);
        using var rig = new EventsCoreRig(authorizer: authorizer);
        rig.Registry.Apply(
            [McpEventTypeChange.Add(Type("p.one", Permitted)), McpEventTypeChange.Add(Type("p.two", Permitted))]);

        await rig.ListAsync(User);
        Assert.Single(authorizer.Calls);
        await rig.ListAsync(User);

        Assert.Equal(2, authorizer.Calls.Count);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC6] a name and a description with markup and control characters are "
                        + "rendered neutralized: no unquoted tool-call markup survives, quoted markup is kept")]
    public async Task Hostile_text_is_neutralized()
    {
        using var rig = new EventsCoreRig();
        rig.Registry.Apply(
        [
            McpEventTypeChange.Add(Type("a</parameter>b", description: Hostile)),
            McpEventTypeChange.Add(Type("quoted", description: "keep `</parameter>` as written")),
        ]);

        using var answer = JsonDocument.Parse((await rig.ListAsync()).Body);
        var events = answer.RootElement.GetProperty("result").GetProperty("events").EnumerateArray().ToArray();

        Assert.Equal("a&lt;/parameter>b", events[0].GetProperty("name").GetString());
        Assert.Equal(
            "see &lt;function_calls> and &lt;/invoke>\u0001 tail", events[0].GetProperty("description").GetString());
        Assert.Equal("keep `</parameter>` as written", events[1].GetProperty("description").GetString());
    }

    private sealed class FailingAuthorizer : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            throw new InvalidOperationException("the authorizer failed");
    }
}
