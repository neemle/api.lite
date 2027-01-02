using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class DeclaredDefaultGateTests
{
    private const string Tools = """
        [Authorize]
        public class DefaultGates
        {
            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
            [McpTool("m.project", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Project(int projectId = 5) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("m.nullable", Description = "d", {MASK})]
            public Task<Outcome<Thing>> Nullable(int? p = 5) => Act.Run();
        }
        """;

    private static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(
        ModelMcpHosts.Source(Tools.Replace(
            "{MASK}", "Mask = \"Masked\", " + ModelMcpRun.Tool, StringComparison.Ordinal)),
        loaded: true));

    [Theory(DisplayName = "[SEC][APIL-240 AC7] a gate is asked about the id the action receives, the declared default "
        + "too")]
    [InlineData("m.project", "{}", "5")]
    [InlineData("m.project", """{"projectId":9}""", "9")]
    [InlineData("m.nullable", "{}", "5")]
    [InlineData("m.nullable", """{"p":9}""", "9")]
    public void The_gate_sees_the_default(string tool, string arguments, string asked)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();

        var answer = session.Call(tool, arguments);

        Assert.False(answer.IsError, answer.Text);
        Assert.Contains("ProjectReach:" + asked, session.Calls);
        Assert.Equal(1, session.Ran);
    }

    [Theory(DisplayName = "[SEC][APIL-240 AC7] a refused default id runs nothing")]
    [InlineData("m.project")]
    [InlineData("m.nullable")]
    public void A_refused_default(string tool)
    {
        var session = new ModelMcpRun.Session(Shared.Value) { Ran = 0 };
        session.Calls.Clear();
        session.Denied.Clear();
        session.Denied.Add("ProjectReach:5");

        var answer = session.Call(tool, "{}");

        Assert.True(answer.IsError);
        Assert.Equal("Forbidden", answer.Text);
        Assert.Equal(0, session.Ran);
    }
}
