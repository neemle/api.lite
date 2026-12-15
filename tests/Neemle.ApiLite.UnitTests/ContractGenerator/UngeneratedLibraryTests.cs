using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UngeneratedLibraryTests
{
    private const string Route = "/api/v1/tenants/{tenantId}/x";

    private const string Owned = "[ApiController(\"tenants/{tenantId}\")] public class C { [Authorize] [K.Keep] "
        + "[Get(\"x\")] public Task<IResult> X(Guid tenantId) => " + Ran + "; }\n";

    [Fact(DisplayName = "[SEC][APIL-199] L3 a library the generator ran on has an endpoint and is reported")]
    public void A_generated_library_is_reported()
    {
        var shop = Declaring("Shop", Owned);

        var refused = PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates, shop);

        Refused(refused,
            $"APILITE063: C.X (assembly {shop.Name}): the gate attribute [Keep] is never asked: assembly "
                + $"{shop.Name} generates the endpoint and does not declare it with [assembly: ApiLiteGate]; declare "
                + $"the model and the gate there, or remove the reference to {shop.Name}",
            $"APILITE064: C.X (assembly {shop.Name}): route '{Route}' names 'tenantId', a model this project "
                + $"declares, but assembly {shop.Name} generates the endpoint without it, so its caller is never "
                + $"asked about that model; declare the model in {shop.Name} with [assembly: ApiLiteModel], or "
                + $"remove the reference to {shop.Name}");
    }

    [Fact(DisplayName = "[SEC][APIL-199] L3 a library no generator ran on has no endpoint and no REST finding")]
    public void A_library_without_generated_code_is_not_reported()
    {
        var shop = Clean(PlacementRun.Library("Shop", Owned));

        var host = Clean(PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates, shop));

        Assert.Null(new PlacementRun.Loaded(host).Of(shop).GetType("Neemle.ApiLite.Generated.ShopEndpoints"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] L3 the same library still serves its tool through the host, which asks "
        + "its gate")]
    public async Task A_tool_of_a_library_without_generated_code_is_still_asked()
    {
        var shop = Clean(PlacementRun.Library("Shop", "public class Tools { " + Tool + "[K.Keep] [Authorize] "
            + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] "
            + "public Task<Outcome<Thing>> Run(Guid tenantId) => " + Done + "; }\n"));

        var host = PlacementRun.Build("Host", PlacementRun.Model + PlacementRun.Gates + Hosting, shop);

        await Mcp(host, "{\"tenantId\":\"" + Id + "\"}", "keep");
    }
}
