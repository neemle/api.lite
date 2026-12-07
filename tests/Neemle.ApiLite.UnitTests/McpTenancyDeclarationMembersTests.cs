using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20: three declarations the refusal of the theory McpTenancyClassificationTests
// .A_declaration_with_the_wrong_members_is_a_build_error does not pin (that theory is left as it was: section 701.1).
// Each is refused with APILITE026 and names the tool.
[Trait("Layer", "Unit")]
public sealed class McpTenancyDeclarationMembersTests
{
    [Theory(DisplayName = "a declaration with an AbsentReason on TenantFree, with no class, or with a null class "
                          + "is refused")]
    [InlineData(
        "McpTenancyClass.TenantFree, Reason = \"user-level\", AbsentReason = \"x\"",
        "TenantFree carries no AbsentReason")]
    [InlineData("", "is not Bound, Resolved or TenantFree")]
    [InlineData("null", "is not Bound, Resolved or TenantFree")]
    public void A_declaration_with_the_wrong_members_is_a_build_error(string arguments, string expected)
    {
        var run = McpTenancyClassificationTests.Run(
            McpTenancyClassificationTests.Fixture($"[McpTenancy({arguments})]"));

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE026");
        Assert.Equal(DiagnosticSeverity.Error, reported.Severity);
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
    }
}
