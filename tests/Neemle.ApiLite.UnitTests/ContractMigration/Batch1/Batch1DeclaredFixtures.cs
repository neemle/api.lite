using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-193: the declared fixtures the first migration batch needs beyond the ones of McpSecurityHarness. They are composed
// from its public members (DeclaredStandard, Compile) and edit nothing of it.
internal static class Batch1DeclaredFixtures
{
    // The declared fixture of McpSecurityHarness with the facts of a request declared: the generated tool stamps the
    // tenant and the scope its models found on RequestFacts before it asks the admission stage, as the Legacy tool did.
    // RequestFacts has a settable TenantId and ScopeId (the Pascal-cased tokens of the two models) and a static Of.
    internal static readonly string WithFacts = Compose();

    private static readonly Lazy<McpSecurityHarness.Built> Compiled = new(() =>
        McpSecurityHarness.Compile(WithFacts, loaded: true));

    internal static McpSecurityHarness.Built DeclaredFactsFixture => Compiled.Value;

    private static string Compose()
    {
        const string audit = "[assembly: ApiLiteDenialAudit(";
        var standard = McpSecurityHarness.DeclaredStandard;
        var at = standard.IndexOf(audit, StringComparison.Ordinal);
        Assert.True(at > 0, "the declared models of the harness changed shape");
        return standard.Insert(at, "[assembly: ApiLiteFacts(typeof(Neemle.ApiLite.RequestFacts))]\n");
    }
}
