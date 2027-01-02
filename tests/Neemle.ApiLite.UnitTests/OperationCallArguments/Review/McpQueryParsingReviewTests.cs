using System;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 10")]
public sealed class McpQueryParsingReviewTests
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
                int projectId,
                [ApiParam("code", MinLength = 3)] string code,
                [ApiParam("size", Minimum = 3)] int? size = 10) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(
            ModelMcpHosts.Source(Tools.Replace(
                "{MASK}", "Mask = \"Masked\", " + ModelMcpRun.Tool,
                StringComparison.Ordinal)),
            true, new ApiGenerator(), new OpenApiGenerator(), new JsonCodecGenerator()));

    [Theory]
    [InlineData("""{"projectId":5,"code":"abc","size":2147483648}""")]
    [InlineData("""{"projectId":5,"code":"abc","size":-2147483649}""")]
    public void Denied_access_precedes_query_integer_parsing(string arguments)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();
        session.Denied.Add("ProjectReach:5");

        var answer = session.Call("r.project", arguments);

        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Contains("ProjectReach:5", session.Calls);
        Assert.Equal(0, session.Ran);
    }

    [Fact]
    public void Granted_access_still_refuses_an_overflowing_query_integer()
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();

        var answer = session.Call(
            "r.project", """{"projectId":5,"code":"abc","size":2147483648}""");

        Assert.True(answer.IsError);
        Assert.Contains("ProjectReach:5", session.Calls);
        Assert.Contains("size", answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, session.Ran);
    }
}
