using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 FULL round 1 (A06, B02): the diagnostics of the MCP security rules point at the tool's method, and a tool
// that stacks tenant-predicate attributes is refused as a REST action is (APILITE021).
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpDiagnosticSiteTests
{
    private static Diagnostic[] Errors(string tools) =>
        [.. Compile(DeclaredVariant(tools)).Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)];

    private const string Tool = """
        [McpTool("t.x", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
        """;

    [Theory(DisplayName = "[SEC][APIL-27][A06] two of the tenant-predicate attributes on an MCP-only tool are "
        + "APILITE021, pointing at the method")]
    [InlineData("[SecOwner]", "[SecMember]")]
    [InlineData("[SecOwner]", "[SecOwnerOrPermission(\"p\")]")]
    [InlineData("[SecMember]", "[SecOwnerOrPermission(\"p\")]")]
    public void Stacked_tenant_predicates_are_APILITE021(string first, string second)
    {
        var errors = Errors($$"""
            [Authorize]
            public class T
            {
                {{first}}
                {{second}}
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid tenantId) => Act.Run();
            }
            """);

        var error = Assert.Single(errors);
        Assert.Equal("APILITE021", error.Id);
        Assert.True(error.Location.IsInSource, error.ToString());
        Assert.Contains("t.x", error.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][A06] one tenant-predicate attribute, or none, is no APILITE021")]
    public void One_tenant_predicate_is_fine()
    {
        Assert.Empty(Errors($$"""
            [Authorize]
            public class T
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid tenantId) => Act.Run();
            }
            """));
    }

    [Fact(DisplayName = "[APIL-27][B02] APILITE034 and APILITE035 point at the tool's method")]
    public void The_security_diagnostics_have_a_location()
    {
        var denial = Assert.Single(Errors($$"""
            public class T
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "missing")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid tenantId) => Act.Run();
            }
            """));
        var role = Assert.Single(Errors($$"""
            [Authorize]
            public class T
            {
                [SecOwner]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                {{Tool}}
                public Task<Outcome<Thing>> X() => Act.Run();
            }
            """));

        Assert.Equal("APILITE034", denial.Id);
        Assert.Equal("APILITE035", role.Id);
        Assert.True(denial.Location.IsInSource, denial.ToString());
        Assert.True(role.Location.IsInSource, role.ToString());
    }
}
