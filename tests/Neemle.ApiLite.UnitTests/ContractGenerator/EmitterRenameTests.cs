using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EmitterRenameTests
{
    private static string Library(string held) =>
        "[ApiController(\"one\")] public class First { [Authorize] [Get(\"{userId}/{" + held + "}\")] "
        + $"public Task<IResult> Get(Guid userId, Guid {held}) => {Ran}; }}\n"
        + "[ApiController(\"two\")] public class Second { [Authorize] [Get(\"tenants/{tenantId}\")] "
        + $"public Task<IResult> Get(Guid tenantId) => {Ran}; }}\n";

    [Fact(DisplayName = "[SEC][APIL-199] a library whose other route holds the token is told to rename it there first")]
    public async Task A_referenced_emitter_is_told_to_rename_before_it_declares()
    {
        var shop = Clean(PlacementRun.Build("Shop", Users + Library("tenantId")));

        var refused = PlacementRun.Build("Host", PlacementRun.Model, shop);

        Assert.Contains($"APILITE064: Second.Get (assembly {shop.Name}): route '/api/v1/two/tenants/{{tenantId}}' "
            + "names 'tenantId', a model this project declares, but assembly " + shop.Name + " generates the "
            + "endpoint without it, so its caller is never asked about that model; rename 'tenantId' in route "
            + $"'/api/v1/one/{{userId}}/{{tenantId}}' of {shop.Name}, which also names 'userId', and then declare "
            + $"the model in {shop.Name} with [assembly: ApiLiteModel], or remove the reference to {shop.Name}",
            refused.Errors);
        var renamed = Clean(PlacementRun.Build("Shop", Users + PlacementRun.Model + Library("orgKey")));
        var host = PlacementRun.Build("Host", PlacementRun.Model, renamed);
        await Rest(host, renamed, "/two/tenants/{tenantId}", 200, "reach");
    }
}
