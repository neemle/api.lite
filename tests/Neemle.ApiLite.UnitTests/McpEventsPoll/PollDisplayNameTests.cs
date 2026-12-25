using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollDisplayNameTests
{
    [Theory(DisplayName = "[UC-045] [APIL-111 AC13] the one display helper answers (no name), replaces control "
                          + "characters and keeps 64 characters")]
    [InlineData(null, "(no name)")]
    [InlineData("", "(no name)")]
    [InlineData("a\r\nb\u0001", "a??b?")]
    public void The_shown_name(string? name, string shown) => Assert.Equal(shown, McpDisplayName.Of(name));

    [Fact(DisplayName = "[UC-045] [APIL-111 AC13] a name over 64 characters is cut at 64")]
    public void A_long_name() => Assert.Equal(new string('x', 64), McpDisplayName.Of(new string('x', 65)));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC13] a name is cut between characters, never inside a surrogate "
                        + "pair")]
    public void A_surrogate_pair_is_not_split()
    {
        var shown = McpDisplayName.Of(new string('x', 63) + "\U0001F600tail");

        Assert.Equal(new string('x', 63) + "\U0001F600", shown);
        Assert.Null(Record.Exception(() => new System.Text.UTF8Encoding(false, true).GetByteCount(shown)));
    }

    [Theory(DisplayName = "[UC-045] [APIL-111] a refusal of an event type reads as English")]
    [InlineData("input", "lone", "has an input schema that is not well-formed text")]
    [InlineData("input", "large", "has an input schema over 65536 bytes")]
    [InlineData("payload", "lone", "has a payload schema that is not well-formed text")]
    [InlineData("payload", "large", "has a payload schema over 65536 bytes")]
    [InlineData("payload", "array", "has a payload schema that is not a JSON object")]
    public void Event_type_texts(string schema, string flaw, string text)
    {
        var value = flaw switch
        {
            "lone" => "{\"a\":\"" + (char)0xD800 + "\"}",
            "large" => new string(' ', 65537),
            _ => "[]",
        };
        var type = EventsCoreFixtures.Type("t");

        var refused = EventsCoreFixtures.Refusal(() => McpEventTypeValidation.Check(
            schema == "input" ? type with { InputSchema = value } : type with { PayloadSchema = value },
            McpEventDelivery.Poll));

        Assert.Equal("MCP event type 't' refused: " + text, refused.Message);
    }

    [Theory(DisplayName = "[UC-045] [APIL-111] a refusal of a tool reads as English")]
    [InlineData("long", "has an argument name over 128 characters")]
    [InlineData("control", "has an argument name with a control character")]
    [InlineData("output", "has an output schema that is not valid JSON")]
    [InlineData("permission", "has a permission name with a control character")]
    public void Tool_texts(string flaw, string text)
    {
        var argument = flaw switch { "long" => new string('a', 129), "control" => "a\n", _ => "arg" };
        var access = flaw == "permission" ? McpToolAccess.Permission("a\n") : McpToolAccess.Public;
        var tool = new McpRuntimeTool(
            new McpToolSpec("t", "a tool", [new(argument, "string", false, null)]), flaw == "output" ? "{" : null,
            new McpToolSecurity(access), call => Task.FromResult(McpWire.ToolText(call.RpcId, "ran")));

        var refused = EventsCoreFixtures.Refusal(() => new InMemoryMcpToolRegistry(() => [], () => true).Add(tool));

        Assert.Equal("MCP tool 't' refused: " + text, refused.Message);
    }

    [Fact(DisplayName = "[UC-045] [APIL-111 AC13] the refusal texts of an event type and of a tool are unchanged")]
    public void The_refusal_texts()
    {
        Assert.Equal(
            "MCP event type 'a?b' refused: x", McpEventTypeValidation.Refused("a\u0001b", "x").Message);
        Assert.Equal(
            "MCP event type '(no name)' refused: its name equals the registered 'b?' when names are compared without "
            + "regard to case",
            McpEventTypeValidation.Collision("", "b\t").Message);
        Assert.Equal("MCP tool 'a?b' refused: x", McpToolValidation.Refused("a\u0001b", "x").Message);
    }
}
