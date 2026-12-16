using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class NoModelHostTests
{
    private static readonly string[] Declarations =
        ["ApiLiteModel", "ApiLiteGate", "ApiLiteFacts", "ApiLiteDenialAudit", "ApiLiteWriteAudit", "McpAccess"];

    public static TheoryData<string, string, string> Bare()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var assertion in BareAssertions.All.Keys)
            foreach (var host in new[] { "lv", "org" })
                foreach (var surface in new[] { "rest", "mcp" })
                    data.Add(assertion, host, surface);
        return data;
    }

    public static TheoryData<string> DemoGenerated()
    {
        var data = new TheoryData<string>();
        foreach (var row in DemoFormTests.Unchanged) data.Add((string)row[0]);
        return data;
    }

    [Fact(DisplayName = "[APIL-185 AC3] the demo builds with no model, no gate, no facts, no audit and no access "
        + "declaration on any tool")]
    public void The_demo_builds_with_no_declaration()
    {
        var built = DemoBuild.Demo;

        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(
            built.Assembly.GetCustomAttributes(false),
            a => a.GetType().Namespace == "Neemle.ApiLite.Declarations" || a is McpAccessAttribute);
        foreach (var file in new[] { "demo/Items.cs", "demo/Fields.cs", "demo/Auth.cs" })
            Assert.All(
                Declarations, word => Assert.DoesNotContain(word, DemoBuild.Source(file), StringComparison.Ordinal));
        Assert.DoesNotContain(
            built.Assembly.GetTypes().SelectMany(t => t.GetMethods()),
            m => m.GetCustomAttributes(typeof(McpAccessAttribute), false).Length > 0);
    }

    [Theory(DisplayName = "[APIL-185 AC3] a generated source of the demo is the byte-identical source the T6 fixture "
        + "captured before the change")]
    [MemberData(nameof(DemoGenerated))]
    public void A_generated_source_is_the_pre_change_source(string file) =>
        new DemoFormTests().A_generated_source_is_unchanged(file, Hash(file));

    [Fact(DisplayName = "[APIL-185 AC3] the demo generates the same set of files, the same tools/list and the same MCP "
        + "wrapper as before the change")]
    public void The_demo_answers_the_pre_change_bytes()
    {
        var fixture = new DemoFormTests();

        fixture.No_file_appears_or_goes();
        fixture.Tools_list_is_unchanged();
        fixture.The_wrapper_is_the_golden();
    }

    [Theory(DisplayName = "[APIL-185 AC3] a host with no model, on REST and on MCP, asks the host nothing and asks the "
        + "plain authorizer for a permission")]
    [MemberData(nameof(Bare))]
    public void A_host_with_no_model_holds_the_assertion(string assertion, string host, string surface) =>
        BareAssertions.All[assertion](GateRigs.Create(host, surface, "bare"));

    [Theory(DisplayName = "[APIL-185 AC3] a host with no model has no declaration in its assembly and no call of the "
        + "access service in what is generated")]
    [InlineData("rest")]
    [InlineData("mcp")]
    public void A_host_with_no_model_generates_no_question(string surface)
    {
        var shape = HostShape.OrgProject;
        var build = surface == "rest" ? GateBuilds.Rest(shape, "bare") : GateBuilds.Mcp(shape, "bare");

        Assert.DoesNotContain(
            build.Assembly.GetCustomAttributes(false), a => a.GetType().Namespace == "Neemle.ApiLite.Declarations");
        foreach (var name in new[]
                 { shape.ReachRoot, shape.GateRoot, shape.ParentOfChild, shape.PermissionRoot, shape.Access })
            Assert.DoesNotContain(name, build.Text, StringComparison.Ordinal);
    }

    private static string Hash(string file) =>
        (string)DemoFormTests.Unchanged.Single(row => (string)row[0] == file)[1];
}
