using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class BadQueryValueMcpTests
{
    private const string Tools = """
        public sealed record Note(System.Collections.Generic.IReadOnlyList<string> Tags);

        [Authorize]
        [ApiController("queried")]
        public class QueryTools
        {
            [Post("p/{projectId}")]
            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
            [McpTool("q.write", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Write(
                int projectId, [ApiParam("size", Minimum = 3)] int? size, Note body) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpHosts.Source(Tools.Replace(
            "{MASK}", "Mask = \"Masked\", " + ModelMcpRun.Tool, StringComparison.Ordinal)),
        true, new ApiGenerator(), new OpenApiGenerator(), new JsonCodecGenerator()));

    [Theory(DisplayName = "[SEC][APIL-240 AC4] an MCP query argument that fails its parse or its rule is refused "
        + "before any permission is asked")]
    [InlineData("""{"projectId":5,"size":1,"tags":[]}""", "size must be at least 3")]
    [InlineData("""{"projectId":5,"size":"x","tags":[]}""", "size")]
    public void A_bad_query_argument(string arguments, string text)
    {
        var session = Session("ProjectReach:5");

        var answer = session.Call("q.write", arguments);

        Assert.True(answer.IsError);
        Assert.Contains(text, answer.Text, StringComparison.Ordinal);
        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-240 AC4] an MCP body is still judged after the permission")]
    public void The_body_stays_after_permission()
    {
        var denied = Session("ProjectReach:5").Call("q.write", """{"projectId":5,"size":3}""");
        var granted = Session("none").Call("q.write", """{"projectId":5,"size":3}""");

        Assert.Equal("Forbidden", denied.Text);
        Assert.True(granted.IsError);
        Assert.Contains("tags", granted.Text, StringComparison.OrdinalIgnoreCase);
    }

    private static ModelMcpRun.Session Session(string denied)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();
        session.Denied.Add(denied);
        return session;
    }
}
