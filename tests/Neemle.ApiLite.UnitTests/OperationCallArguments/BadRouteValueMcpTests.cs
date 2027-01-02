using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class BadRouteValueMcpTests
{
    private const string Tools = """
        [Authorize]
        [ApiController("routed")]
        public class RouteTools
        {
            [Get("p/{projectId}/c/{code}")]
            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
            [McpTool("r.project", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Project(
                int projectId, [ApiParam("code", MinLength = 3)] string code,
                [ApiParam("size", Minimum = 3)] int? size = null) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpHosts.Source(Tools.Replace(
            "{MASK}", "Mask = \"Masked\", " + ModelMcpRun.Tool, StringComparison.Ordinal)),
        true, new ApiGenerator(), new OpenApiGenerator(), new JsonCodecGenerator()));

    [Theory(DisplayName = "[SEC][APIL-240 AC4] an MCP route argument that cannot be read or breaks its rule is "
        + "refused before any permission is asked")]
    [InlineData("""{"projectId":5,"code":"ab"}""", "code must be at least 3 characters")]
    [InlineData("""{"projectId":"x","code":"abc"}""", "projectId")]
    public void A_bad_route_argument(string arguments, string text)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();
        session.Denied.Add("ProjectReach:5");

        var answer = session.Call("r.project", arguments);

        Assert.True(answer.IsError);
        Assert.Contains(text, answer.Text, StringComparison.Ordinal);
        Assert.Empty(session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "[SEC][APIL-240 AC4] a refused permission still answers before an MCP query argument is "
        + "judged")]
    public void A_bad_query_argument()
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();
        session.Denied.Add("ProjectReach:5");

        var answer = session.Call("r.project", """{"projectId":5,"code":"abc","size":1}""");

        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, session.Ran);
    }
}
