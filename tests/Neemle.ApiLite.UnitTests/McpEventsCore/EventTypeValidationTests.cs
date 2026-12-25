using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventTypeValidationTests
{
    private readonly EventsSignalRecorder signal = new();

    private InMemoryMcpEventTypeRegistry Registry(McpEventDelivery enabled = McpEventDelivery.Poll) =>
        new(() => enabled, signal);

    private void Refused(
        McpEventType type, string named, string reason, McpEventDelivery enabled = McpEventDelivery.Poll)
    {
        var registry = Registry(enabled);

        var message = Refusal(() => registry.Add(type)).Message;

        Assert.Contains($"'{named}'", message, StringComparison.Ordinal);
        Assert.Contains(reason, message, StringComparison.Ordinal);
        Assert.Equal(0, registry.Version);
        Assert.Empty(signal.Published);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] a type with no access descriptor is refused naming the type and "
                        + "nothing is published")]
    public void No_access_is_refused() =>
        Refused(WithoutAccess("naked.type"), "naked.type", "declares no access");

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] the zero access kind is no access: there is no open default")]
    public void The_unset_kind_is_refused() =>
        Refused(Type("unset", new McpToolSecurity(default)), "unset", "declares no access");

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC4] a permission access needs a valid permission name and the other "
                        + "kinds take none")]
    public void Permission_names_are_checked()
    {
        Refused(Type("p1", new McpToolSecurity(new McpToolAccess(McpAccessKind.Permission))), "p1", "permission name");
        Refused(Type("p2", new McpToolSecurity(McpToolAccess.Permission(" "))), "p2", "empty permission name");
        var open = new McpToolSecurity(new McpToolAccess(McpAccessKind.Public, "x"));
        var signedIn = new McpToolSecurity(new McpToolAccess(McpAccessKind.Authenticated, "x"));

        Refused(Type("p3", open), "p3", "takes none");
        Refused(Type("p4", signedIn), "p4", "takes none");
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] each access kind a host may declare is accepted")]
    public void Declared_access_is_accepted()
    {
        var registry = Registry();

        registry.Apply(
        [
            McpEventTypeChange.Add(Type("a", new McpToolSecurity(McpToolAccess.Public))),
            McpEventTypeChange.Add(Type("b", new McpToolSecurity(McpToolAccess.Authenticated))),
            McpEventTypeChange.Add(Type("c", new McpToolSecurity(McpToolAccess.Permission("events.read")))),
        ]);

        Assert.Equal(["a", "b", "c"], Names(registry.Snapshot()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC7] an empty delivery set is refused naming the type")]
    public void An_empty_delivery_is_refused() =>
        Refused(Type("e", delivery: 0), "e", "no delivery mode");

    [Fact(DisplayName = "[UC-045] [APIL-108 AC7] an unknown delivery mode is refused naming the type")]
    public void An_unknown_mode_is_refused() =>
        Refused(Type("u", delivery: (McpEventDelivery)8), "u", "does not exist", McpEventDelivery.Poll);

    [Fact(DisplayName = "[UC-045] [APIL-108 AC7] a mode the host did not enable is refused naming the type, also "
                        + "when another mode of the same set is enabled")]
    public void A_mode_the_host_did_not_enable_is_refused()
    {
        Refused(Type("w", delivery: McpEventDelivery.Webhook), "w", "did not enable");
        Refused(Type("pw", delivery: McpEventDelivery.Poll | McpEventDelivery.Webhook), "pw", "did not enable");
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC7] every non-empty subset of the enabled modes is accepted")]
    [InlineData(McpEventDelivery.Poll)]
    [InlineData(McpEventDelivery.Push)]
    [InlineData(McpEventDelivery.Webhook)]
    [InlineData(McpEventDelivery.Poll | McpEventDelivery.Push)]
    [InlineData(McpEventDelivery.Poll | McpEventDelivery.Push | McpEventDelivery.Webhook)]
    public void Enabled_subsets_are_accepted(McpEventDelivery modes)
    {
        var registry = Registry(McpEventDelivery.Poll | McpEventDelivery.Push | McpEventDelivery.Webhook);

        Assert.Equal(1, registry.Add(Type("ok", delivery: modes)));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] a missing type is refused with no name")]
    public void A_missing_type_is_refused()
    {
        var registry = Registry();

        var missing = new McpEventTypeChange(McpEventTypeChangeKind.Add, null, null);

        Assert.Contains("(no name)", Refusal(() => registry.Apply([missing])).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC4] a blank name, one over the limit, with a control character or with "
                          + "a lone surrogate is refused")]
    [InlineData("", "(no name)", "empty name")]
    [InlineData("  ", "  ", "empty name")]
    [InlineData("line\nbreak", "line?break", "control character")]
    public void Names_are_checked(string name, string shown, string reason) =>
        Refused(Type(name), shown, reason);

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] a name or a description with a lone surrogate has no UTF-8 form and "
                        + "is refused")]
    public void Lone_surrogates_are_refused()
    {
        var lone = "bad" + (char)0xD800 + "text";

        Refused(Type(lone), lone, "name that is not well-formed");
        Refused(Type("d2", description: lone), "d2", "description that is not well-formed");
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] a name over 128 characters is refused and the refusal shows 64")]
    public void A_long_name_is_refused() =>
        Refused(Type(new string('n', 129)), new string('n', 64), "over 128 characters");

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] a description that is missing or not well-formed is refused")]
    public void Descriptions_are_checked()
    {
        Refused(Type("d1", description: null!), "d1", "no description text");
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] an empty description is accepted: the host may have nothing to add")]
    public void An_empty_description_is_accepted() => Assert.Equal(1, Registry().Add(Type("blank", description: "")));

    [Theory(DisplayName = "[UC-045] [APIL-108 AC4] a schema that is missing, not JSON, not an object or not "
                          + "well-formed is refused")]
    [InlineData(null, "no input schema")]
    [InlineData("{", "not a JSON object")]
    [InlineData("[]", "not a JSON object")]
    [InlineData("true", "not a JSON object")]
    public void Input_schemas_are_checked(string? schema, string reason) =>
        Refused(Type("s") with { InputSchema = schema! }, "s", reason);

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] the payload schema is checked the same way, and a schema with a lone "
                        + "surrogate is refused")]
    public void Payload_schemas_are_checked()
    {
        var lone = "{\"a\":\"" + (char)0xD800 + "\"}";

        Refused(Type("s") with { PayloadSchema = "{" }, "s", "payload schema that is not a JSON object");
        Refused(Type("t") with { InputSchema = lone }, "t", "input schema that is not well-formed");
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC4] a schema over 65536 bytes is refused, by characters and by bytes")]
    public void Large_schemas_are_refused()
    {
        var characters = "{\"d\":\"" + new string('x', McpRegistryLimits.MaxSchemaBytes) + "\"}";
        var bytes = "{\"d\":\"" + new string('é', McpRegistryLimits.MaxSchemaBytes - 100) + "\"}";

        Refused(Type("big") with { PayloadSchema = characters }, "big", "over 65536 bytes");
        Refused(Type("wide") with { InputSchema = bytes }, "wide", "over 65536 bytes");
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC4] a schema nested deeper than the parser reads is refused, not "
                          + "thrown at list time")]
    [InlineData(65)]
    [InlineData(100)]
    public void A_deep_schema_is_refused(int levels)
    {
        var registry = Registry();

        var refused = Refusal(() => registry.Add(Type("deep") with { InputSchema = NestedJson.Objects(levels) }));

        Assert.Equal(
            "MCP event type 'deep' refused: has an input schema that is not a JSON object", refused.Message);
        Assert.Equal(0, registry.Version);
        Assert.Empty(signal.Published);
    }
}
