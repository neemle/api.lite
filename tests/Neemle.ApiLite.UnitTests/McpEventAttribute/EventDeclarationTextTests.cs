using Xunit;
using static Neemle.ApiLite.Tests.EventDeclarationFixture;

namespace Neemle.ApiLite.Tests;

// The name and the description of a declared event type are the application's text, written into generated C#: each is
// carried as data.
[Trait("Layer", "Unit")]
public sealed class EventDeclarationTextTests
{
    [Fact(DisplayName = "[SEC][UC-045] [APIL-114] quotes, backslashes and line breaks of a name and a description "
                        + "arrive as they were declared")]
    public void Text_is_carried_whole()
    {
        var host = Load("""
            [McpEvent("q\"uote\\back", Description = "say \"hi\" \\ \r\nnext\u2028line\"); }")]
            [Authorize]
            public sealed record Quoted(string Id);
            """);
        using var services = Services();

        Seed(services, host);

        var type = Assert.Single(Registered(services).Types.Values);
        Assert.Equal(
            ("q\"uote\\back", "say \"hi\" \\ \r\nnext\u2028line\"); }"), (type.Name, type.Description));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114] a line break in a name compiles and is refused at start-up")]
    public void A_name_with_a_line_break_is_refused()
    {
        var host = Load("""
            [McpEvent("two\r\n\"lines")] [Authorize] public sealed record Broken(string Id);
            """);
        using var services = Services();

        var refused = Assert.Throws<McpRegistryException>(() => Seed(services, host));

        Assert.Contains("has a name with a control character", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Registered(services).Types);
    }
}
