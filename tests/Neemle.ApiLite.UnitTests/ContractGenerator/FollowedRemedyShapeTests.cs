using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FollowedRemedyShapeTests
{
    private const string Tenants = PlacementRun.Model + PlacementRun.Gates;

    private const string Both = "{\"tenantId\":\"" + Id + "\",\"userId\":\"" + Id + "\"}";

    private const string Signed = "[Authorize] ";

    private const string Gate = "[K.Keep] ";

    private const string OnTenant =
        "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private const string OnUser = "[McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")] ";

    private const string Reasonless = "[McpAccess(McpAccessClass.Unscoped)] ";

    private const string ToAsk = " (Bound to 'userId' to have it asked) and this project declare the model with "
        + "[assembly: ApiLiteModel]";

    private static readonly Lazy<PlacementRun.Unit> Other =
        new(() => Clean(PlacementRun.Library("Users", Users)));

    private static string Source(string attributes) => "public class Tools { " + Tool + attributes
        + "public Task<Outcome<Thing>> Run(Guid tenantId, Guid userId) => " + Done + "; }\n";

    private static PlacementRun.Unit Shop(string attributes) =>
        Clean(PlacementRun.Library("Shop", Source(attributes)));

    private static string Missing(string carrier, string remedy) =>
        $"APILITE064: {carrier}: parameter 'userId' names 'userId', a model assembly {Other.Value.Name} declares, "
        + "but this project, which generates the call, does not, so its caller is never asked about that model; "
        + remedy;

    private static async Task Followed(string attributes, string asked)
    {
        var host = PlacementRun.Build("Host", Tenants + Users + Hosting + Source(attributes), Other.Value);
        await Mcp(host, Both, asked);
    }

    [Fact(DisplayName = "[SEC][APIL-199] an own public tool bound elsewhere adds [Authorize] with the declaration")]
    public async Task An_own_public_bound_tool()
    {
        var refused = PlacementRun.Build("Host", PlacementRun.Model + Hosting + Source(OnTenant), Other.Value);

        Assert.Contains(Missing("Tools.Run", "declare the model here with [assembly: ApiLiteModel] and add "
            + "[Authorize]; to have the caller asked about it, also add " + OnUser.TrimEnd()
            + " beside the tool's other [McpAccess]"), refused.Errors);
        await Followed(Signed + OnTenant + OnUser, "reach,other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] an own gated tool without access is never offered Unscoped")]
    public async Task An_own_gated_tool_without_access()
    {
        var refused = PlacementRun.Build("Host", Tenants + Hosting + Source(Gate), Other.Value);

        Assert.Contains(Missing("Tools.Run", "declare the model here with [assembly: ApiLiteModel] and give the tool "
            + OnUser.TrimEnd() + " and [Authorize]"), refused.Errors);
        await Followed(Signed + Gate + OnTenant + OnUser, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] an own gated tool that is Unscoped without a Reason replaces it")]
    public async Task An_own_gated_tool_without_a_reason()
    {
        var written = Signed + Gate + Reasonless;

        var refused = PlacementRun.Build("Host", Tenants + Hosting + Source(written), Other.Value);

        Assert.Contains("APILITE025: Tools.Run ([McpTool(\"a.x\")]): an unscoped declaration needs a non-blank "
            + "Reason stating why no model applies", refused.Errors);
        Assert.Contains(Missing("Tools.Run", "declare the model here with [assembly: ApiLiteModel] and replace it "
            + "with " + OnUser.TrimEnd()), refused.Errors);
        await Followed(Signed + Gate + OnTenant + OnUser, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public library tool bound elsewhere is told to add [Authorize]")]
    public async Task A_public_library_bound_tool()
    {
        var shop = Shop(OnTenant);

        var refused = PlacementRun.Build("Host", PlacementRun.Model + Hosting, shop, Other.Value);

        Assert.Contains(Missing($"Tools.Run (assembly {shop.Name})", "declare the model here with [assembly: "
            + $"ApiLiteModel], {shop.Name} must add [Authorize]; to have the caller asked about it, {shop.Name} must "
            + $"add {OnUser.TrimEnd()}; or remove the reference to {shop.Name}"), refused.Errors);
        var host = PlacementRun.Build(
            "Host", Tenants + Users + Hosting, Shop(Signed + OnTenant + OnUser), Other.Value);
        await Mcp(host, Both, "reach,other");
    }

    [Theory(DisplayName = "[SEC][APIL-199] a gated library tool is told what it needs, and then asks its gate")]
    [InlineData(Gate, "must add [Authorize] and give the tool an [McpAccess]")]
    [InlineData(Gate + Signed + Reasonless, "must replace its Unscoped [McpAccess] with another")]
    [InlineData(Signed, "must give the tool an [McpAccess]")]
    public async Task A_gated_library_tool(string written, string needs)
    {
        var shop = Shop(written);

        var refused = PlacementRun.Build("Host", Tenants + Hosting, shop, Other.Value);

        Assert.Contains(Missing($"Tools.Run (assembly {shop.Name})",
            $"{shop.Name} {needs}{ToAsk}, or remove the reference to {shop.Name}"), refused.Errors);
        var host = PlacementRun.Build(
            "Host", Tenants + Users + Hosting, Shop(Signed + Gate + OnTenant + OnUser), Other.Value);
        await Mcp(host, Both, "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a gate on a record type whose methods are all tools says to put it on each")]
    public async Task A_record_type_gate_beside_tools()
    {
        var source = "{0}[ApiController(\"r\")] public record R { [Get(\"x\")] " + Tool + OnTenant + Signed
            + "{1}public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n";
        var head = Tenants + Hosting;

        var refused = PlacementRun.Build("Host", head + source.Replace("{0}", Gate).Replace("{1}", ""));

        Refused(refused, "APILITE063: R: the gate attribute [Keep] is never asked: it is on a type, and a gate is "
            + "read from a method only; put it on each action or tool, or remove it");
        var followed = PlacementRun.Build("Host", head + source.Replace("{0}", "").Replace("{1}", Gate));
        await Mcp(followed, "{\"tenantId\":\"" + Id + "\"}", "keep");
    }

    [Fact(DisplayName = "[SEC][APIL-199] [Authorize] on a deriving record names the tool it is to protect")]
    public void A_deriving_record_is_told_about_tools()
    {
        const string source = "public record B { " + Tool + "[McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] "
            + "public Task<Outcome<Thing>> Run() => " + Done + "; }\n{0}public record D : B;\n";

        var refused = PlacementRun.Build("Host", Hosting + source.Replace("{0}", Signed));

        Refused(refused, "APILITE063: D: the gate attribute [Authorize] is never asked: D declares no action or "
            + "tool of its own, and a verb or [McpTool] is not inherited, so it protects nothing and B.Run stays "
            + "public; remove it from D, or declare on D the tool it is to protect");
        Clean(PlacementRun.Build("Host", Hosting + source.Replace("{0}", "")));
    }
}
