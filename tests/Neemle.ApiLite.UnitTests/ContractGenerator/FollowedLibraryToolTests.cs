using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FollowedLibraryToolTests
{
    private const string Arguments = "{\"userId\":\"" + Id + "\"}";

    private const string Signed = "[Authorize] ";

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")] ";

    private const string Unscoped = "[McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] ";

    private const string Reasonless = "[McpAccess(McpAccessClass.Unscoped)] ";

    private const string Mark = "mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    private const string ToAsk = " (Bound to 'userId' to have it asked)";

    private const string Project = " and this project declare the model with [assembly: ApiLiteModel]";

    private static readonly Lazy<PlacementRun.Unit> Other =
        new(() => Clean(PlacementRun.Library("Users", Users)));

    private static string Source(string attributes) => "public class Tools { " + Tool + attributes
        + "public Task<Outcome<Thing>> Run(Guid userId) => " + Done + "; }\n";

    private static PlacementRun.Unit Shop(string attributes) =>
        Clean(PlacementRun.Library("Shop", Source(attributes)));

    private static PlacementRun.Unit Host(PlacementRun.Unit shop, string declarations = "") =>
        PlacementRun.Build("Host", declarations + Hosting, shop, Other.Value);

    private static string Missing(string carrier, string remedy) =>
        $"APILITE064: {carrier}: parameter 'userId' names 'userId', a model assembly {Other.Value.Name} declares, "
        + "but this project, which generates the call, does not, so its caller is never asked about that model; "
        + remedy;

    [Fact(DisplayName = "[SEC][APIL-199] F4 a public library tool: Unscoped with a Reason, or [Authorize] with "
        + "Bound, and neither leads to a second error")]
    public async Task A_public_library_tool()
    {
        var shop = Shop("");

        Refused(Host(shop), Missing($"Tools.Run (assembly {shop.Name})",
            $"{shop.Name} must {Mark}, or add [Authorize] and an [McpAccess]{ToAsk}{Project}, or remove the "
            + $"reference to {shop.Name}"));
        await Mcp(Host(Shop(Unscoped)), Arguments, "");
        await Mcp(Host(Shop(Signed + Bound), Users), Arguments, "other");
    }

    [Fact(DisplayName = "[SEC][APIL-199] F4 a library tool that is Unscoped without a Reason is told to give one")]
    public async Task A_library_tool_without_a_reason()
    {
        var shop = Shop(Signed + Reasonless);

        Refused(Host(shop), Missing($"Tools.Run (assembly {shop.Name})",
            $"{shop.Name} must give its Unscoped [McpAccess] a Reason, or remove the reference to {shop.Name}"));
        await Mcp(Host(Shop(Signed + Unscoped)), Arguments, "");
    }

    [Fact(DisplayName = "[SEC][APIL-199] a public library tool with a gate only the library declares is told all "
        + "that the call needs")]
    public async Task A_public_library_tool_with_an_undeclared_gate()
    {
        const string tools = "public class Tools { " + Tool + "[K.Keep] {0}public Task<Outcome<Thing>> "
            + "Run(Guid tenantId) => " + Done + "; }\n";
        const string bound = "[Authorize] [McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = "
            + "\"tenantId\")] ";
        const string declared = PlacementRun.Model + PlacementRun.Gates;
        var shop = Clean(PlacementRun.Library("Shop", declared + tools.Replace("{0}", "")));

        Assert.Contains($"APILITE063: Tools.Run (assembly {shop.Name}): the gate attribute [Keep] is never asked: "
            + $"assembly {shop.Name} declares it with [assembly: ApiLiteGate] but this project, which generates the "
            + "call, does not; declare the model and the gate here and give the tool [Authorize] and an [McpAccess] "
            + $"that asks about 'tenantId' (replacing an Unscoped one) in {shop.Name}, or remove the reference to "
            + shop.Name,
            PlacementRun.Build("Host", Hosting, shop).Errors);
        var followed = Clean(PlacementRun.Library("Shop", declared + tools.Replace("{0}", bound)));
        await Mcp(PlacementRun.Build("Host", declared + Hosting, followed), "{\"tenantId\":\"" + Id + "\"}",
            "keep");
    }

    [Theory(DisplayName = "[SEC][APIL-199] F4 an own public tool is told to add [Authorize] with its access, or to "
        + "mark it Unscoped")]
    [InlineData("", " and give the tool [McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = \"userId\")] "
        + "and [Authorize], or " + Mark)]
    [InlineData(Signed, " and give the tool [McpAccess(McpAccessClass.Bound, Model = \"userId\", Arg = "
        + "\"userId\")], or " + Mark)]
    public async Task An_own_tool_without_access(string written, string beside)
    {
        var refused = PlacementRun.Build("Host", Hosting + Source(written), Other.Value);

        Refused(refused, Missing("Tools.Run", "declare the model here with [assembly: ApiLiteModel]" + beside));
        var bound = PlacementRun.Build("Host", Users + Hosting + Source(Signed + Bound), Other.Value);
        await Mcp(bound, Arguments, "other");
        await Mcp(PlacementRun.Build("Host", Hosting + Source(written + Unscoped), Other.Value), Arguments, "");
    }

    [Fact(DisplayName = "[SEC][APIL-199] F4 an own tool that is Unscoped without a Reason is told to give one, or to "
        + "replace it")]
    public async Task An_own_tool_without_a_reason()
    {
        var refused = PlacementRun.Build("Host", Hosting + Source(Reasonless), Other.Value);

        Refused(refused, Missing("Tools.Run", "give its Unscoped [McpAccess] a Reason, or declare the model here "
            + "with [assembly: ApiLiteModel] and replace it with " + Bound.TrimEnd() + " and add [Authorize]"));
        await Mcp(PlacementRun.Build("Host", Hosting + Source(Unscoped), Other.Value), Arguments, "");
        var bound = PlacementRun.Build("Host", Users + Hosting + Source(Signed + Bound), Other.Value);
        await Mcp(bound, Arguments, "other");
    }
}
