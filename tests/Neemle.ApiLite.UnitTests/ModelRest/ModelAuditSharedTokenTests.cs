using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelAuditSharedTokenTests
{
    private const string Root = """
        [assembly: ApiLiteModel("id", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant))]

        """;

    private const string Other = """
        [assembly: ApiLiteModel("other", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessScope),
            Parent = "id", ParentOf = nameof(LvAccess.ScopeTenantId))]

        """;

    private const string Action =
        "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")]"
        + "[Get(\"x/{id}\")] public Task A(Guid id) => Task.CompletedTask;";

    private static string[] Audit018(string declarations) =>
        [.. GeneratorCompileHarness.Run(
                ModelRestRun.Compile(Action, declarations, ModelRestHosts.LeaseVibeTypes), new ApiGenerator())
            .Diagnostics.Where(d => d.Id == "APILITE018").Select(d => d.GetMessage())];

    [Fact(DisplayName = "APILITE018: with a declared root model of the route's name, an authenticated action with a "
                        + "permission and a denial audit is accepted with no audit service declared; with no model "
                        + "declared the same action is refused")]
    public void One_name_for_both_tokens_with_a_root_model_is_accepted()
    {
        Assert.Empty(Audit018(Root));
        Assert.NotEmpty(Audit018(""));
    }

    [Fact(DisplayName = "APILITE018: the same action with a second declared model of another name under the root is "
                        + "accepted too")]
    public void The_tenant_token_alone_on_the_root_model_is_accepted()
    {
        Assert.Empty(Audit018(Root + Other));
    }
}
