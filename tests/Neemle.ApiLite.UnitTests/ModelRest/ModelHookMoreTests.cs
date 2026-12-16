using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelHookMoreTests
{
    private static string Member(string attributes, string route, string parameters) =>
        "[Authorize]" + attributes + "[Get(\"" + route + "\")] public Task<IResult> A(" + parameters + ") => null!;";

    [Fact(DisplayName = "a route that names two declared tokens is refused, the first binds from its hook and the "
                        + "second is read from the route")]
    public void Two_declared_tokens_bind_only_the_first()
    {
        var run = ModelRestRun.Run(
            Member("", "x/{tenantId}/{scopeId}", "Guid tenantId, Guid scopeId"), ModelRestHosts.LeaseVibe,
            ModelRestHosts.LeaseVibeTypes);

        Assert.Contains(run.Diagnostics, d => d.Id == "APILITE002");
        var text = ModelRestRun.Action(run.Text("ApiLite.Endpoints.g.cs"), "x/{tenantId}/{scopeId}");
        Assert.Contains("var tenantId = global::LvFacts.Of(ctx).TenantId!.Value;", text);
        Assert.Contains("var __rv_scopeId = global::System.Guid.TryParse(ctx.Request.RouteValues[\"scopeId\"]", text);
        Assert.DoesNotContain("ITenantAccess", text);
    }

    [Fact(DisplayName = "registration requires the declared service of a route that is already refused for its second "
                        + "token, and no access service of the library")]
    public void Registration_of_two_tokens_names_both_services()
    {
        var registration = ModelRestRun.Registration(
            Member("", "x/{tenantId}/{scopeId}", "Guid tenantId, Guid scopeId"), ModelRestHosts.LeaseVibe,
            ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("typeof(global::LvAccess)", registration);
        Assert.DoesNotContain("ITenantAccess", registration);
    }

    [Fact(DisplayName = "a declaring host with no facts type asks a permission that no model route carries with the "
                        + "caller and the permission only")]
    public void A_host_without_facts_asks_the_plain_permission_question()
    {
        var run = ModelRestRun.Run(
            "[Authorize][RequirePermission(\"p.free\")][Get(\"plain\")] public Task<IResult> A() => null!;",
            ModelRestHosts.LeaseVibeModels
            + "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.ModelFreePermissions.v1\", \"p.free\")]\n",
            ModelRestHosts.LeaseVibeTypes);

        var text = ModelRestRun.Action(run.Text("ApiLite.Endpoints.g.cs"), "plain");
        Assert.Contains("HasPermissionAsync(__uid, \"p.free\")", text);
        Assert.DoesNotContain("RequestFacts", text);
    }
}
