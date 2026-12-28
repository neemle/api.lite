using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class MarkedMemberRunTests
{
    private const string Tools = """
        public sealed record Row(
            [property: System.Text.Json.Serialization.JsonRequired] string? Note = null, string? Free = null);

        public sealed record Batch(
            [property: System.Text.Json.Serialization.JsonRequired] List<string>? Labels,
            [property: System.Text.Json.Serialization.JsonRequired] string? Title,
            [property: System.Text.Json.Serialization.JsonRequired] int? Count,
            [property: System.Text.Json.Serialization.JsonRequired] List<Row>? Rows,
            List<string>? Loose = null);

        [Authorize]
        public class BatchTools
        {
            [McpTool("m.batch", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Take(Batch batch) => Act.Run();

            [McpTool("m.spelt", Description = "d", Mask = "Masked",
                Arguments = new[] { "batch.Title = heading | caption" }, {TOOL})]
            public Task<Outcome<Thing>> Spelt(Batch batch) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpRun.Free(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)), loaded: true));

    private static (McpSecurityHarness.Answer Answer, int Ran) Call(string arguments, string tool = "m.batch")
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        var answer = session.Call(tool, arguments);
        return (answer, session.Ran);
    }

    [Theory(DisplayName = "[SEC][APIL-212 AC17] a member marked required that may be null, left out of an MCP call, "
                          + "is a validation tool error naming it, and the action does not run")]
    [InlineData("m.batch", """{"title":"t","count":1,"rows":[]}""", "labels is required")]
    [InlineData("m.batch", """{"labels":null,"count":1,"rows":[]}""", "title is required")]
    [InlineData("m.batch", """{"labels":null,"title":null,"rows":[]}""", "count is required")]
    [InlineData("m.batch", """{"labels":null,"title":null,"count":"","rows":[]}""", "count is required")]
    [InlineData("m.batch", """{"labels":null,"title":null,"count":null}""", "rows is required")]
    [InlineData("m.batch", """{"labels":null,"title":null,"count":null,"rows":[{}]}""", "rows[0].note is required")]
    [InlineData("m.spelt", """{"labels":null,"count":null,"rows":[]}""", "heading or caption is required")]
    public void A_marked_member_left_out_is_refused(string tool, string arguments, string message)
    {
        var (answer, ran) = Call(arguments, tool);

        IdentifierRefusalTests.AssertInvalid(answer, message);
        Assert.Equal(0, ran);
    }

    [Theory(DisplayName = "[APIL-212 AC17] a marked member that may be null is taken when sent as null or with a "
                          + "value")]
    [InlineData("m.batch", """{"labels":null,"title":null,"count":null,"rows":null}""")]
    [InlineData("m.batch", """{"labels":["a"],"title":"","count":2,"rows":[{"note":null}]}""")]
    [InlineData("m.batch", """{"labels":[],"title":null,"count":null,"rows":null}""")]
    [InlineData("m.spelt", """{"labels":null,"caption":null,"count":null,"rows":[{"note":"n"}]}""")]
    public void A_marked_member_that_was_sent_runs(string tool, string arguments)
    {
        var (answer, ran) = Call(arguments, tool);

        Assert.False(answer.IsError, answer.Text);
        Assert.Equal(1, ran);
    }

    [Fact(DisplayName = "[SEC][APIL-212 AC18] a nullable string list that is not marked still refuses no values")]
    public void An_unmarked_nullable_list_still_refuses_no_values()
    {
        var (answer, ran) = Call("""{"labels":null,"title":null,"count":null,"rows":null,"loose":[]}""");

        Assert.Equal((true, McpArgs.EmptySetArgumentMessage("loose"), 0), (answer.IsError, answer.Text, ran));
    }

    [Theory(DisplayName = "[APIL-212 AC17] tools/list marks a member marked required as required, unless a call may "
                          + "send it under more than one name")]
    [InlineData("m.batch", "count,labels,rows,title")]
    [InlineData("m.spelt", "count,labels,rows")]
    public async Task The_tool_list_marks_marked_members(string name, string expected)
    {
        using var provider = new ServiceCollection().BuildServiceProvider();
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");

        var wire = await Shared.Value.Registration.Create(provider).AnswerAsync(
            "tools/list", request.RootElement.Clone(), "2", new McpCaller(Guid.NewGuid().ToString()), provider,
            new ApiLiteOptions());

        using var listed = JsonDocument.Parse(wire);
        var required = listed.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Single(tool => tool.GetProperty("name").GetString() == name)
            .GetProperty("inputSchema").GetProperty("required")
            .EnumerateArray().Select(x => x.GetString()!).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(expected, string.Join(",", required));
    }
}
