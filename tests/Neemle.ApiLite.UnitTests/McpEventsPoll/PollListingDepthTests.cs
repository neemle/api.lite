using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollListingDepthTests
{
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC12] an event schema nested 61 levels is accepted and events/list "
                          + "answers 200")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_event_schema_of_61_levels_is_listed(bool input)
    {
        using var rig = new EventsCoreRig();
        rig.Registry.Add(Typed("deep", input, PollSchemas.Nested(61)));

        var reply = await rig.ListAsync();

        Assert.Equal(200, reply.Status);
        Assert.Equal(["deep"], Names(reply.Body, "events"));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC12] an event schema nested 62 levels is refused at registration "
                          + "and the other types stay listed")]
    [InlineData(true, "input schema")]
    [InlineData(false, "payload schema")]
    public async Task An_event_schema_of_62_levels_is_refused(bool input, string what)
    {
        using var rig = new EventsCoreRig();
        rig.Registry.Add(Type("kept"));

        var refused = Record.Exception(() => rig.Registry.Add(Typed("deep", input, PollSchemas.Nested(62))));
        var reply = await rig.ListAsync();

        Assert.Equal(200, reply.Status);
        Assert.Equal(["kept"], Names(reply.Body, "events"));
        Assert.Equal(
            $"MCP event type 'deep' refused: has an {what} nested over 61 levels",
            Assert.IsType<McpRegistryException>(refused).Message);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC12] arrays count as levels: 61 accepted, 62 refused")]
    [InlineData(61, true)]
    [InlineData(62, false)]
    public void Arrays_are_levels(int levels, bool accepted)
    {
        using var rig = new EventsCoreRig();
        var schema = "{\"a\":" + new string('[', levels - 1) + new string(']', levels - 1) + "}";

        var refused = Record.Exception(() => rig.Registry.Add(Typed("deep", true, schema)));

        Assert.Equal(accepted, refused is null);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] an event schema past the reader's 64 levels keeps the refusal "
                        + "of a text that is not a JSON object")]
    public void A_schema_past_the_reader_limit_keeps_its_refusal()
    {
        using var rig = new EventsCoreRig();

        var refused = Refusal(() => rig.Registry.Add(Typed("deep", true, PollSchemas.Nested(65))));

        Assert.Equal(
            "MCP event type 'deep' refused: has an input schema that is not a JSON object", refused.Message);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] a runtime tool output schema of 61 levels is accepted and "
                        + "tools/list answers in both eras")]
    public async Task An_output_schema_of_61_levels_is_listed()
    {
        using var rig = new EventsCoreRig();
        Tools(rig).Add(Tool("deep", PollSchemas.Nested(61), null));

        await AssertListedInBothEras(rig, "deep");
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] a runtime tool output schema of 62 levels is refused and the "
                        + "other tools stay listed")]
    public async Task An_output_schema_of_62_levels_is_refused()
    {
        using var rig = new EventsCoreRig();
        Tools(rig).Add(Tool("kept", null, null));

        var refused = Record.Exception(() => Tools(rig).Add(Tool("deep", PollSchemas.Nested(62), null)));

        await AssertListedInBothEras(rig, "kept");
        Assert.Equal(
            "MCP tool 'deep' refused: has a output schema nested over 61 levels",
            Assert.IsType<McpRegistryException>(refused).Message);
        Assert.DoesNotContain("deep", Tools(rig).Snapshot().Added.Keys);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] an argument schema of 59 levels, the braces around the fragment "
                        + "counted, is accepted and tools/list answers in both eras")]
    public async Task An_argument_schema_of_59_levels_is_listed()
    {
        using var rig = new EventsCoreRig();
        Tools(rig).Add(Tool("deep", null, "\"a\":" + PollSchemas.Nested(58)));

        await AssertListedInBothEras(rig, "deep");
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC12] an argument schema of 60 levels is refused and the other tools "
                        + "stay listed")]
    public async Task An_argument_schema_of_60_levels_is_refused()
    {
        using var rig = new EventsCoreRig();
        Tools(rig).Add(Tool("kept", null, null));

        var argument = "\"a\":" + PollSchemas.Nested(59);

        var refused = Record.Exception(() => Tools(rig).Add(Tool("deep", null, argument)));

        await AssertListedInBothEras(rig, "kept");
        Assert.Equal(
            "MCP tool 'deep' refused: has a schema of 'arg' nested over 59 levels",
            Assert.IsType<McpRegistryException>(refused).Message);
    }

    private static McpEventType Typed(string name, bool input, string schema) => input
        ? Type(name) with { InputSchema = schema }
        : Type(name) with { PayloadSchema = schema };

    private static IMcpToolRegistry Tools(EventsCoreRig rig) => rig.Services.GetRequiredService<IMcpToolRegistry>();

    private static McpRuntimeTool Tool(string name, string? output, string? argument)
    {
        McpToolArgumentSpec[] args = argument is null
            ? []
            : [new("arg", "object", false, null, Schema: argument)];
        return new McpRuntimeTool(
            new McpToolSpec(name, "a tool", args), output, new McpToolSecurity(McpToolAccess.Public),
            call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran")));
    }

    private static async Task AssertListedInBothEras(EventsCoreRig rig, string name)
    {
        var modern = await rig.CallAsync("tools/list", null);
        using var request = JsonDocument.Parse(ToolsList);
        var legacy = await LegacyPinHost.Registration.Create(rig.Services).AnswerAsync(
            "tools/list", request.RootElement, "1", new McpCaller(null), rig.Services, new ApiLiteOptions());

        Assert.Equal(200, modern.Status);
        Assert.Contains(name, Names(modern.Body, "tools"));
        Assert.Contains(name, Names(legacy, "tools"));
    }

    private static string[] Names(string body, string list)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 128 });
        return [.. document.RootElement.GetProperty("result").GetProperty(list).EnumerateArray()
            .Select(x => x.GetProperty("name").GetString()!)];
    }
}
