using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): the services an MCP host registration names for a tool, by what the tool declares.
// A tenant or scope argument that is named asks ITenantAccess; one left empty names nothing, so it asks nothing.
[Trait("Layer", "Unit")]
public sealed class RegistrationRequirementTests
{
    private static string Registration(string tenancy)
    {
        var source = $$"""
            using System;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            public sealed class Tooling
            {
                [Authorize]
                {{tenancy}}
                [McpTool("t", Description = "d")]
                public Task Go(Guid tenantId) => Task.CompletedTask;
            }
            [McpToolHost] public partial class Host : McpHost;
            """;
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Req", source, GeneratorCompileHarness.ShippedReferences()),
            new RegistrationGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return GeneratorCompileHarness.Flat(run.Text(RegistrationGenerator.McpHint));
    }

    [Theory(DisplayName = "an authenticated tool that names a tenant or a scope asks the tenant access, and one that names "
                          + "none, an empty name or a null name asks only the authenticator")]
    [InlineData("[McpTenancy(McpTenancyClass.Bound, TenantArg = \"tenantId\")]", true)]
    [InlineData("[McpTenancy(McpTenancyClass.Bound, ScopeArg = \"tenantId\")]", true)]
    [InlineData("[McpTenancy(McpTenancyClass.Bound, TenantArg = \"\")]", false)]
    [InlineData("[McpTenancy(McpTenancyClass.Bound, TenantArg = null)]", false)]
    [InlineData("[McpTenancy(McpTenancyClass.TenantFree, Reason = \"nothing to ask\")]", false)]
    public void A_named_tenant_or_scope_asks_the_tenant_access(string tenancy, bool asks)
    {
        var text = Registration(tenancy);

        Assert.Contains("typeof(global::Neemle.ApiLite.IAuthenticator)", text, StringComparison.Ordinal);
        Assert.Equal(asks, text.Contains("typeof(global::Neemle.ApiLite.ITenantAccess)", StringComparison.Ordinal));
    }
}
