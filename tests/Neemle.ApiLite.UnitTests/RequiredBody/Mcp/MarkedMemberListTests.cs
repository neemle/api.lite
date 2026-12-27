using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-212 in list mode: a marked member that may be null, left out of a call, is an entry of errors.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class MarkedMemberListTests
{
    private const string Tools = """
        public sealed record Batch(
            [property: System.Text.Json.Serialization.JsonRequired] List<string>? Labels,
            [property: System.Text.Json.Serialization.JsonRequired] string? Title,
            [property: System.Text.Json.Serialization.JsonRequired] int? Count,
            List<string> Tags);

        public sealed record Ruled(
            [property: Neemle.ApiLite.Validation.MinLength(2)] string? Code,
            [property: System.Text.Json.Serialization.JsonRequired] string? Title,
            [property: Neemle.ApiLite.Validation.Required, System.Text.Json.Serialization.JsonRequired] string? Name);

        public sealed record Row(
            [property: System.Text.Json.Serialization.JsonRequired] string? Note = null, string? Free = null);

        public sealed record Nested(List<Row>? Rows, List<string> Tags);

        [Authorize]
        public class BatchTools
        {
            [McpTool("m.batch", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Take(Batch batch) => Act.Run();

            [McpTool("m.spelt", Description = "d", Mask = "Masked",
                Arguments = new[] { "batch.Title = heading | caption" }, {TOOL})]
            public Task<Outcome<Thing>> Spelt(Batch batch) => Act.Run();

            [McpTool("m.ruled", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Checked(Ruled batch) => Act.Run();

            [McpTool("m.nested", Description = "d", Mask = "Masked", {TOOL})]
            public Task<Outcome<Thing>> Inner(Nested batch) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpRun.Free(Tools.Replace("{TOOL}", ModelMcpRun.Tool, StringComparison.Ordinal)),
        new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteValidationErrors"] = "list",
        }),
        new ValidationGenerator()));

    private sealed record Entry(string Field, string Code, string Message);

    private static (McpSecurityHarness.Answer Answer, int Ran) Call(string tool, string arguments)
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        var answer = session.Call(tool, arguments);
        return (answer, session.Ran);
    }

    private static Entry[] Errors(McpSecurityHarness.Answer answer)
    {
        using var document = JsonDocument.Parse(answer.Wire);
        return [.. document.RootElement.GetProperty("result").GetProperty("structuredContent").GetProperty("errors")
            .EnumerateArray().Select(error => new Entry(
                error.GetProperty("field").GetString()!, error.GetProperty("code").GetString()!,
                error.GetProperty("message").GetString()!))];
    }

    [Theory(DisplayName = "[SEC][APIL-212][APIL-129] in list mode a marked member that may be null, left out, is an "
                          + "error with the code required, after the lists, named by the argument a call would send")]
    [InlineData("m.batch", """{"tags":[]}""",
        "labels:labels is required,title:title is required,count:count is required")]
    [InlineData("m.batch", "{}",
        "tags:tags is required,labels:labels is required,title:title is required,count:count is required")]
    [InlineData("m.batch", """{"tags":[],"labels":[],"title":null,"count":""}""", "count:count is required")]
    [InlineData("m.spelt", """{"tags":[],"count":1}""",
        "labels:labels is required,heading:heading or caption is required")]
    public void A_marked_member_left_out_is_listed(string tool, string arguments, string expected)
    {
        var (answer, ran) = Call(tool, arguments);

        var errors = Errors(answer);
        Assert.Equal((true, "validation", 0), (answer.IsError, answer.Kind, ran));
        Assert.Equal(expected, string.Join(",", errors.Select(error => error.Field + ":" + error.Message)));
        Assert.All(errors, error => Assert.Equal("required", error.Code));
        Assert.Equal(errors[0].Message, answer.Text);
    }

    [Fact(DisplayName = "[APIL-212][APIL-129] in list mode the marked members follow the errors of the rules, and a "
                        + "member a rule has reported keeps the rule's entry alone")]
    public void Marked_members_follow_the_rules()
    {
        var (answer, ran) = Call("m.ruled", """{"code":"x"}""");

        var errors = Errors(answer);
        Assert.Equal((true, 0), (answer.IsError, ran));
        Assert.Equal(["code", "name", "title"], errors.Select(error => error.Field));
        Assert.Equal("title is required", errors[^1].Message);
        Assert.Equal(errors[0].Message, answer.Text);
    }

    [Fact(DisplayName = "[APIL-129] in list mode a marked member left out inside a list element is refused where it is "
                        + "bound: one message and no errors")]
    public void A_nested_marked_member_left_out_is_a_single_error()
    {
        var (answer, ran) = Call("m.nested", """{"tags":[],"rows":[{}]}""");

        IdentifierRefusalTests.AssertInvalid(answer, "rows[0].note is required");
        Assert.DoesNotContain("\"errors\"", answer.Wire, StringComparison.Ordinal);
        Assert.Equal(0, ran);
    }

    [Theory(DisplayName = "[APIL-212][APIL-129] in list mode a marked member sent as null is taken")]
    [InlineData("m.batch", """{"tags":[],"labels":[],"title":null,"count":null}""")]
    [InlineData("m.spelt", """{"tags":[],"labels":null,"caption":null,"count":null}""")]
    public void A_marked_member_sent_as_null_runs(string tool, string arguments)
    {
        var (answer, ran) = Call(tool, arguments);

        Assert.False(answer.IsError, answer.Text);
        Assert.Equal(1, ran);
    }
}
