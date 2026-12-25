using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpUnreadableIdTests
{
    private const string Tools = """
        [Authorize]
        public class IdTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "lists across all")]
            [McpTool("v.bound", Description = "d", Mask = "Masked", View = typeof(ThingView),
                Serialized = typeof(MmJson))]
            public Task<Outcome<Thing>> Bound(Guid? tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p", AbsentReason = "lists across all")]
            [McpTool("v.number", Description = "d", Mask = "Masked", View = typeof(ThingView),
                Serialized = typeof(MmJson))]
            public Task<Outcome<Thing>> Number(int? p) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "root")]
            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("v.resolved", Description = "d", Mask = "Masked", View = typeof(ThingView),
                Serialized = typeof(MmJson))]
            public Task<Outcome<Thing>> Resolved(Guid root, Guid? id = null) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Built = new(() =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(Tools), loaded: true));

    [Theory(DisplayName = "[SEC][APIL-207 AC13] a sent, unreadable optional id of a Bound or Resolved tool is a "
                          + "validation error, no model is asked and the action does not run")]
    [InlineData("v.bound", "{\"tenantId\":\"xyz\"}", "tenantId must be a UUID; got \"xyz\".")]
    [InlineData("v.number", "{\"p\":\"xyz\"}", "p must be a whole number; got \"xyz\".")]
    [InlineData("v.resolved", "{\"root\":\"aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa\",\"id\":\"xyz\"}",
        "id must be a UUID; got \"xyz\".")]
    public void An_unreadable_optional_id_asks_nothing(string tool, string arguments, string start)
    {
        var session = new ModelMcpRun.Session(Built.Value);
        session.Ran = 0;

        var answer = session.Call(tool, arguments);

        Assert.True(answer.IsError);
        Assert.Equal("validation", answer.Kind);
        Assert.StartsWith(start, answer.Text, StringComparison.Ordinal);
        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }
}
