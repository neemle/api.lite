// TRANSITIONAL: APIL-199 deletes this directory
//
// APIL-194 (APIL-143 T6d2), LegacyCoveragePin rule (TL ruling 5e6955ee): the rows below are verbatim copies from
// origin/main 0fa6cf0 of rows this leaf retired from the Legacy form (the declared form is asserted where they were).
// They drive Legacy-only lines of the generator that the unit gate (100% of Generator, Runtime and Runner) still counts,
// and only those the coverage-gaps log of the tip of PR 43 named. APIL-199 removes the Legacy reader and this file.
//
//   McpToolGenerator.Security.cs lines 105-106 and the branch at line 104 (1 of 2)
//       -> Pin_A_permission_on_an_optional_scope_is_refused
//          (origin/main McpSecurityGapTests.A_permission_on_an_optional_scope_is_refused)
using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class LegacyCoveragePinApil194Tests
{
    private const string Tool = """
        [McpTool("t.x", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
        """;

    private static Diagnostic Refused(string source) =>
        Assert.Single(Compile(source).Diagnostics, d => d.Severity == DiagnosticSeverity.Error);

    [Fact(DisplayName = "[Pin APIL-194] a permission on a tool whose scope is optional is APILITE035: the scope's "
                        + "tenant is asked")]
    public void Pin_A_permission_on_an_optional_scope_is_refused()
    {
        var error = Refused(Variant($$"""
            public class T
            {
                [RequirePermission("p")]
                [McpTenancy(McpTenancyClass.Bound, ScopeArg = "scopeId", AbsentReason = "lists across scopes")]
                {{Tool}}
                public Task<Outcome<Thing>> X(Guid? scopeId) => Act.Run();
            }
            """));

        Assert.Equal("APILITE035", error.Id);
        Assert.Contains(
            "a permission on a scope-bound tool is asked about the scope's tenant: ScopeArg 'scopeId' must be a "
            + "required Guid argument", error.GetMessage(), StringComparison.Ordinal);
    }
}
