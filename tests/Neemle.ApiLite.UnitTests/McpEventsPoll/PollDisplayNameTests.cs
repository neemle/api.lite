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
