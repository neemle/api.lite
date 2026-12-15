using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FollowedToolRemedyTests
{
    private const string Head = PlacementRun.Model + PlacementRun.Gates + Hosting;

    private const string Arguments = "{\"tenantId\":\"" + Id + "\"}";

    private const string Signed = "[Authorize] ";

    private const string Gate = "[K.Keep] ";

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private const string Unscoped = "[McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] ";

    private const string Asking = "an [McpAccess] that asks about 'tenantId' (replacing an Unscoped one)";

    private const string Mark = "mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    private static string Source(string attributes) => "public class Tools { " + Tool + attributes
        + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";

    private static PlacementRun.Unit Host(string attributes) =>
        PlacementRun.Build("Host", Head + Source(attributes));

    private static string Never(string gate, string why) =>
        $"APILITE063: Tools.Run ([McpTool(\"a.x\")]): the gate attribute [{gate}] is never asked: {why}";

    private static string Unclassified(string choices) => "APILITE022: Tools.Run ([McpTool(\"a.x\")]): the tool "
        + $"carries no access declaration. {choices}; an unclassified tool is refused, never defaulted.";

    [Fact(DisplayName = "[SEC][APIL-199] a public gated Bound tool: add [Authorize], or remove the gate and mark it "
        + "Unscoped")]
    public async Task A_public_gated_bound_tool()
    {
        Refused(Host(Bound + Gate), Never("Keep", "the tool authenticates nobody; add [Authorize], or remove the "
            + "gate and " + Mark + " instead"));

        await Mcp(Host(Bound + Gate + Signed), Arguments, "keep");
        await Mcp(Host(Unscoped), Arguments, "");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public gated Unscoped tool: add [Authorize] and Bound, or remove the "
        + "gate")]
    public async Task A_public_gated_unscoped_tool()
    {
        Refused(Host(Unscoped + Gate), Never("Keep", "the tool authenticates nobody; add [Authorize] and " + Asking
            + ", or remove the gate and " + Mark + " instead"));

        await Mcp(Host(Bound + Gate + Signed), Arguments, "keep");
        await Mcp(Host(Unscoped), Arguments, "");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public Bound tool: add [Authorize], or replace the access with Unscoped "
        + "and its Reason")]
    public async Task A_public_bound_tool()
    {
        Refused(Host(Bound), Never("McpAccess", "the tool authenticates nobody, so its model is never asked; add "
            + "[Authorize], or replace its [McpAccess] with [McpAccess(McpAccessClass.Unscoped, Reason = ...)]"));

        await Mcp(Host(Bound + Signed), Arguments, "reach");
        await Mcp(Host(Unscoped), Arguments, "");
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE022 offers only declarations that build for this tool")]
    [InlineData("", "Declare Unscoped with a Reason, or add [Authorize] and declare Bound or Resolved",
        Unscoped, "", Bound + Signed, "reach")]
    [InlineData(Signed, "Declare Bound, Resolved or Unscoped with a Reason",
        Unscoped + Signed, "", Bound + Signed, "reach")]
    [InlineData(Signed + Gate, "Declare Bound or Resolved, which names the id its gate asks about",
        Bound + Signed + Gate, "keep", Bound + Signed + Gate, "keep")]
    [InlineData(Gate, "Add [Authorize] and declare Bound or Resolved, which names the id its gate asks about, or "
        + "remove the gate and declare Unscoped with a Reason", Bound + Signed + Gate, "keep", Unscoped, "")]
    public async Task An_unclassified_tool(
        string written, string choices, string first, string asked, string second, string then)
    {
        Refused(Host(written), Unclassified(choices));

        await Mcp(Host(first), Arguments, asked);
        await Mcp(Host(second), Arguments, then);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 for a gate declared elsewhere names what the own tool needs "
        + "beside the declaration")]
    [InlineData(Gate, " and give the tool [Authorize] and " + Asking)]
    [InlineData(Gate + Bound, " and give the tool [Authorize]")]
    [InlineData(Gate + Signed + Unscoped, " and give the tool " + Asking)]
    public async Task A_gate_declared_elsewhere_on_an_own_tool(string written, string beside)
    {
        var models = Clean(PlacementRun.Library("Shop", PlacementRun.Model + PlacementRun.Gates));
        var refused = PlacementRun.Build("Host", PlacementRun.Model + Hosting + Source(written), models);

        Assert.Contains("APILITE063: Tools.Run: the gate attribute [Keep] is never asked: assembly "
            + $"{models.Name} declares it with [assembly: ApiLiteGate] but this project, which generates the call, "
            + "does not; declare the model and the gate here" + beside, refused.Errors);
        await Mcp(PlacementRun.Build("Host", Head + Source(Gate + Signed + Bound), models), Arguments, "keep");
    }
}
