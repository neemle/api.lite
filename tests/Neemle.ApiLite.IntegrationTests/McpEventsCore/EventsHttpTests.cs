using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class EventsHttpTests : IAsyncLifetime
{
    private const string Head =
        """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    private const string Alert = """{"name":"alert.raised","description":"Raised","delivery":["poll"]""";

    private const string Created =
        """,{"name":"orders.created","description":"Created","delivery":["poll","push"]""";

    private const string Schemas = ""","inputSchema":{"type":"object"},"payloadSchema":{"type":"object"}}""";

    private const string Golden = Head + Alert + Schemas + Created + Schemas + "]}}";

    private const string Initialize =
        """{"jsonrpc":"2.0","id":1,"result":{"protocolVersion":"2025-06-18","capabilities":{"tools":{}}"""
        + ""","serverInfo":{"name":"events-server","version":"1.0.0"}}}""";

    private static readonly McpEventType Orders = Type("orders.created", McpToolAccess.Public, "Created")
        with { Delivery = McpEventDelivery.Poll | McpEventDelivery.Push };

    private EventsHttpRig rig = null!;

    public async Task InitializeAsync() => rig = await EventsHttpRig.StartAsync(events: true);

    public Task DisposeAsync() => rig.DisposeAsync().AsTask();

    private static McpEventType Type(string name, McpToolAccess access, string description) =>
        new(name, description, McpEventDelivery.Poll, """{"type":"object"}""", """{"type":"object"}""")
        {
            Security = new McpToolSecurity(access),
        };

    private static string[] Names(string body)
    {
        using var document = JsonDocument.Parse(body);
        return [.. document.RootElement.GetProperty("result").GetProperty("events").EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!)];
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC1] over HTTP events/list answers exactly the golden JSON for a registry "
                        + "of two event types")]
    public async Task The_list_over_http_is_the_golden()
    {
        var alert = Type("alert.raised", McpToolAccess.Public, "Raised");
        rig.Registry.Apply([McpEventTypeChange.Add(Orders), McpEventTypeChange.Add(alert)]);

        var reply = await rig.ModernAsync("events/list");

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Golden, reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] over HTTP an anonymous caller, a signed-in caller without the "
                        + "permission and a permitted caller each see only the types they may subscribe to")]
    public async Task Visibility_over_http()
    {
        await using var signedIn = await EventsHttpRig.StartAsync(events: true, authenticated: true);
        McpEventTypeChange[] types =
        [
            McpEventTypeChange.Add(Type("a.public", McpToolAccess.Public, "p")),
            McpEventTypeChange.Add(Type("b.signed", McpToolAccess.Authenticated, "s")),
            McpEventTypeChange.Add(Type("c.permitted", McpToolAccess.Permission("events.read"), "r")),
        ];
        rig.Registry.Apply(types);
        signedIn.Registry.Apply(types);

        var anonymous = await rig.ModernAsync("events/list");
        var plain = await signedIn.ModernAsync("events/list", EventsHttpRig.Plain);
        var granted = await signedIn.ModernAsync("events/list", EventsHttpRig.Granted);

        Assert.Equal(["a.public"], Names(anonymous.Body));
        Assert.Equal(["a.public", "b.signed"], Names(plain.Body));
        Assert.Equal(["a.public", "b.signed", "c.permitted"], Names(granted.Body));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC3] over HTTP server/discover advertises the extension with Events on")]
    public async Task Discover_advertises_the_extension()
    {
        var reply = await rig.ModernAsync("server/discover");

        using var document = JsonDocument.Parse(reply.Body);
        var capabilities = document.RootElement.GetProperty("result").GetProperty("capabilities");
        Assert.Equal(
            """{"io.modelcontextprotocol/events":{"listChanged":true}}""",
            capabilities.GetProperty("extensions").GetRawText());
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC2] on the legacy era events/list is an unknown method with Events "
                        + "on, and the initialize bytes are the pinned ones")]
    public async Task The_legacy_era_does_not_know_events()
    {
        var list = await rig.LegacyAsync("events/list");
        var initialize = await rig.LegacyAsync("initialize");

        Assert.Equal(200, list.Status);
        Assert.Contains("\"code\":-32601", list.Body, StringComparison.Ordinal);
        GoldenJson.AssertByteExact(Initialize, initialize.Body);
    }
}
