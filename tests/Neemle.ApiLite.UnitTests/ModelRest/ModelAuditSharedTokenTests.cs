using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelAuditSharedTokenTests
{
    private const string Root = """
        [assembly: ApiLiteModel("id", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant))]

        """;

    private const string Action =
        "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")]"
        + "[Get(\"x/{id}\")] public Task A(Guid id) => Task.CompletedTask;";

    private static BuildProperties Tokens(string tenant, string scope) =>
        new(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteTenantRouteToken"] = tenant,
            ["build_property.ApiLiteScopeRouteToken"] = scope,
        });

    private static string[] Audit018(BuildProperties properties) =>
        [.. GeneratorCompileHarness.Run(
                ModelRestRun.Compile(Action, Root, ModelRestHosts.LeaseVibeTypes), properties, new ApiGenerator())
            .Diagnostics.Where(d => d.Id == "APILITE018").Select(d => d.GetMessage())];

    [Fact(DisplayName = "APILITE018: with both route tokens configured to one name and a declared root model of that "
                        + "name, an authenticated action with a permission and a denial audit is accepted with no audit "
                        + "service declared")]
    public void One_name_for_both_tokens_with_a_root_model_is_accepted()
    {
        Assert.Empty(Audit018(Tokens("id", "id")));
    }

    [Fact(DisplayName = "APILITE018: the same action with the tenant token configured to the root model's name and a "
                        + "different scope token is accepted too")]
    public void The_tenant_token_alone_on_the_root_model_is_accepted()
    {
        Assert.Empty(Audit018(Tokens("id", "other")));
    }
}
