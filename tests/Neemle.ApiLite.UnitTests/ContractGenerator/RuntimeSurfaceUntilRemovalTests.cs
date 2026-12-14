using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RuntimeSurfaceUntilRemovalTests
{
    private const string Tenant = "33333333-3333-3333-3333-333333333333";

    [Theory(DisplayName = "McpPermission reads a tenant id from text: none names no tenant, an id names it")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(Tenant, Tenant)]
    public void A_tenant_text_is_read(string? text, string? expected)
    {
        Assert.True(McpPermission.TryTenantOf(text, out var tenant));

        Assert.Equal(expected, tenant?.ToString());
    }

    [Theory(DisplayName = "McpPermission refuses a tenant text that is no id, the empty id included")]
    [InlineData("acme")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public void A_text_that_is_no_tenant_id_is_refused(string text)
    {
        Assert.False(McpPermission.TryTenantOf(text, out var tenant));

        Assert.Null(tenant);
    }

    [Fact(DisplayName = "McpPermission asks each named tenant once and skips a candidate that names none")]
    public async Task A_candidate_that_names_no_tenant_is_skipped()
    {
        var authorizer = new Recording();
        var tenant = Guid.Parse(Tenant);

        var answer = await McpPermission.AskAsync(authorizer, "u", "p", [null, tenant, tenant]);

        Assert.True(answer.Allowed);
        Assert.Equal([tenant], authorizer.Asked);
    }

    [Fact(DisplayName = "the tenancy and owner-or-permission attributes the runtime still ships read back")]
    public void The_shipped_attributes_read_back()
    {
        var declared = new McpTenancyAttribute(McpTenancyClass.Resolved)
        {
            Kind = "k", IdArg = "i", Reason = "r", TenantArg = "t", ScopeArg = "s", AbsentReason = "a",
        };

        Assert.Equal(
            (McpTenancyClass.Resolved, "k", "i", "r", "t", "s", "a"),
            (declared.Tenancy, declared.Kind, declared.IdArg, declared.Reason, declared.TenantArg, declared.ScopeArg,
                declared.AbsentReason));
        Assert.NotNull(new RequireTenantOwnerOrPermissionAttribute("p.owner"));
    }

    private sealed class Recording : IAuthorizer
    {
        public List<Guid?> Asked { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
        {
            Asked.Add(tenantId);
            return Task.FromResult(true);
        }
    }
}
