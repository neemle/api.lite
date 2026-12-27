using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class IdentifierRefusalTests
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    private const string Tools = """
        [Authorize]
        public class IdTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("i.tenant", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Tenant(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "ws")]
            [McpTool("i.text", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Text(string ws) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "ws", AbsentReason = "lists across all")]
            [McpTool("i.optionaltext", Description = "d", {MASK})]
            public Task<Outcome<Thing>> OptionalText(string? ws = null) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "jobId", Arg = "jobId")]
            [McpTool("i.job", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Job(string jobId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("i.intp", Description = "d", {MASK})]
            public Task<Outcome<Thing>> IntP(string p) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("i.org", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Org(string orgId) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "typed arguments")]
            [McpTool("i.typed", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Typed(Guid id, int count, double weight) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "an aliased argument")]
            [McpTool("i.aliased", Description = "d", Arguments = new[] { "id = id | thingId" }, {MASK})]
            public Task<Outcome<Thing>> Aliased(Guid id) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "a declared literal")]
            [McpTool("i.declared", Description = "d", Malformed = new[] { "id = bad id" }, {MASK})]
            public Task<Outcome<Thing>> Declared(Guid id) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "a required date")]
            [McpTool("i.dated", Description = "d", Required = new[] { "due" }, {MASK})]
            public Task<Outcome<Thing>> Dated(System.DateTime? due) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "required nullable arguments")]
            [McpTool("i.listed", Description = "d", Required = new[] { "key", "count", "flag" }, {MASK})]
            public Task<Outcome<Thing>> Listed(Guid? key, int? count, bool? flag, double? ratio = null) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "a required id with a declared literal")]
            [McpTool("i.literal", Description = "d", Required = new[] { "key" },
                Malformed = new[] { "key = bad key" }, {MASK})]
            public Task<Outcome<Thing>> Literal(Guid? key) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "one of two spellings")]
            [McpTool("i.grouped", Description = "d", Arguments = new[] { "code = code | number" },
                RequiredGroups = new[] { "code | number" }, {MASK})]
            public Task<Outcome<Thing>> Grouped(int? code) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "a required set")]
            [McpTool("i.tagged", Description = "d", Required = new[] { "tags" }, {MASK})]
            public Task<Outcome<Thing>> Tagged(System.Collections.Generic.List<string>? tags) => Act.Run();
        }
        """;

    internal static void AssertInvalid(McpSecurityHarness.Answer answer, string message) =>
        Assert.Equal((true, message, "validation"), (answer.IsError, answer.Text, answer.Kind));

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(
            ModelMcpHosts.Source(Tools.Replace(
                "{MASK}", "Mask = \"Masked\", " + ModelMcpRun.Tool, StringComparison.Ordinal)),
            loaded: true));

    private static ModelMcpRun.Session Start()
    {
        var session = new ModelMcpRun.Session(Shared.Value);
        session.Ran = 0;
        session.Asked.Clear();
        return session;
    }

    [Theory(DisplayName = "[SEC][APIL-210 AC18] an identifier or a required typed argument that cannot be read is a "
        + "validation tool error naming it, nothing is asked and the action does not run")]
    [InlineData("i.text", "{\"ws\":\"not-a-guid\"}", "ws must be a valid guid")]
    [InlineData("i.text", "{\"ws\":\"00000000-0000-0000-0000-000000000000\"}", "ws must be a valid guid")]
    [InlineData("i.text", "{\"ws\":\"\"}", "ws is required")]
    [InlineData("i.optionaltext", "{\"ws\":\"\"}", "ws must not be empty")]
    [InlineData("i.job", "{\"jobId\":\"12x\"}", "jobId must be a valid long")]
    [InlineData("i.job", "{\"jobId\":\"\"}", "jobId is required")]
    [InlineData("i.intp", "{\"p\":\"x\"}", "p must be a valid int")]
    [InlineData("i.org", "{\"orgId\":\"\"}", "orgId is required")]
    [InlineData("i.tenant", "{\"tenantId\":\"00000000-0000-0000-0000-000000000000\"}", "tenantId must be a valid guid")]
    [InlineData("i.tenant", "{\"tenantId\":\"not-a-guid\"}", "tenantId must be a valid guid")]
    [InlineData("i.typed", "{\"id\":\"x\",\"count\":1,\"weight\":1}", "id must be a valid guid")]
    [InlineData("i.typed", "{\"id\":\"" + Id + "\",\"count\":\"abc\",\"weight\":1}", "count must be a valid int")]
    [InlineData("i.typed", "{\"id\":\"" + Id + "\",\"count\":1,\"weight\":\"NaN\"}", "weight must be a valid number")]
    [InlineData("i.aliased", "{\"thingId\":\"x\"}", "id or thingId must be a valid guid")]
    [InlineData("i.declared", "{\"id\":\"x\"}", "bad id")]
    [InlineData("i.declared", "{\"id\":\"\"}", "id is required")]
    [InlineData("i.typed", "{\"id\":\"\",\"count\":1,\"weight\":1}", "id is required")]
    [InlineData("i.typed", "{\"id\":\"" + Id + "\",\"count\":\"\",\"weight\":1}", "count is required")]
    [InlineData("i.typed", "{\"id\":\"" + Id + "\",\"count\":1,\"weight\":\"\"}", "weight is required")]
    [InlineData("i.aliased", "{\"thingId\":\"\"}", "id or thingId is required")]
    [InlineData("i.aliased", "{\"id\":\"\",\"thingId\":null}", "id or thingId is required")]
    [InlineData("i.dated", "{\"due\":\"\"}", "due is required")]
    [InlineData("i.dated", "{\"due\":\"  \"}", "due is required")]
    [InlineData("i.listed", "{\"key\":\"\",\"count\":1,\"flag\":true}", "key is required")]
    [InlineData("i.listed", "{\"key\":\"" + Id + "\",\"count\":\"\",\"flag\":true}", "count is required")]
    [InlineData("i.literal", "{\"key\":\"\"}", "key is required")]
    [InlineData("i.grouped", "{\"code\":\"\"}", "code or number is required")]
    public void An_unreadable_value_is_a_validation_error(string tool, string arguments, string message)
    {
        var session = Start();

        var answer = session.Call(tool, arguments);

        AssertInvalid(answer, message);
        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "[APIL-210 AC18] a required date that cannot be read is a validation tool error naming it")]
    public void An_unreadable_required_date_is_a_validation_error()
    {
        var session = Start();

        var answer = session.Call("i.dated", "{\"due\":\"soon\"}");

        Assert.Equal((true, "validation"), (answer.IsError, answer.Kind));
        Assert.StartsWith("due is not a date: \"soon\".", answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "[APIL-210 AC18] a required set that cannot be read is a tool error naming it")]
    public void An_unreadable_required_set_is_a_tool_error()
    {
        var session = Start();

        var answer = session.Call("i.tagged", "{\"tags\":[\" \"]}");

        Assert.Equal((true, "tags must not contain blank values.", 0), (answer.IsError, answer.Text, session.Ran));
    }

    [Theory(DisplayName = "[APIL-210 AC18] the same tools run when every value reads")]
    [InlineData("i.typed", "{\"id\":\"" + Id + "\",\"count\":\"2\",\"weight\":1.5}")]
    [InlineData("i.aliased", "{\"thingId\":\"" + Id + "\"}")]
    [InlineData("i.dated", "{\"due\":\"2026-08-01\"}")]
    [InlineData("i.listed", "{\"key\":\"" + Id + "\",\"count\":1,\"flag\":false,\"ratio\":\"\"}")]
    [InlineData("i.grouped", "{\"number\":2}")]
    public void Readable_values_run(string tool, string arguments)
    {
        var session = Start();

        Assert.False(session.Call(tool, arguments).IsError);
        Assert.Equal(1, session.Ran);
    }
}
