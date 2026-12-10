// APIL-27 FULL round 2 N2-6 (QA observation O1, mutant G7)
using System.Globalization;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// The text of the three diagnostics an MCP tool's security rules report (APILITE021, APILITE034, APILITE035) is the
// tool first and the reason second. The whole text is compared, so a reporter that hands the two to the message in the
// other order, or hands one of them twice, is red.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpDiagnosticMessageTextTests
{
    private static Diagnostic Only(string tools, string id) =>
        Assert.Single(Compile(DeclaredVariant(tools)).Diagnostics, d => d.Id == id);

    private static string Where(string type, string method, string tool) =>
        $"Sec.{type}.{method} ([McpTool(\"{tool}\")])";

    [Fact(DisplayName = "[SEC][APIL-27][N2-6] APILITE021 on an MCP tool reads: the tool as the action, 'MCP' as the "
        + "route, then the REST sentence")]
    public void APILITE021_names_the_tool_then_the_surface()
    {
        var diagnostic = Only("""
            [Authorize]
            public class Stacked
            {
                [SecOwner]
                [SecMember]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("t.stacked", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Act1(Guid tenantId) => Act.Run();
            }
            """, "APILITE021");

        var expected = string.Format(
            CultureInfo.InvariantCulture, ApiGenerator.BothTenantPredicateAttributes.MessageFormat.ToString(),
            Where("Stacked", "Act1", "t.stacked"), "MCP");
        Assert.Equal(expected, diagnostic.GetMessage(CultureInfo.InvariantCulture));
        Assert.StartsWith(
            "Action 'Sec.Stacked.Act1 ([McpTool(\"t.stacked\")])' (route 'MCP') carries more than one gate "
            + "attribute.",
            diagnostic.GetMessage(CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-6] APILITE034 reads: the tool, a colon, then the reason")]
    public void APILITE034_names_the_tool_then_the_reason()
    {
        var diagnostic = Only("""
            public class Free
            {
                [RequirePermission("p")]
                [AuditPermissionDenial("item", "write")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.free", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Open() => Act.Run();
            }
            """, "APILITE034");

        Assert.Equal(
            "Sec.Free.Open ([McpTool(\"t.free\")]): the declaration needs a model to file the row against, and the "
            + "tool declares no required argument of a declared model whose chain ends at a Guid id, typed as the "
            + "host declared it",
            diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }

    [Fact(DisplayName = "[SEC][APIL-27][N2-6] APILITE035 reads: the tool, a colon, then the reason")]
    public void APILITE035_names_the_tool_then_the_reason()
    {
        var diagnostic = Only("""
            [Authorize]
            public class Gated
            {
                [SecMember]
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("t.member", Description = "d", Mask = "m",
                    View = typeof(ThingView), Serialized = typeof(SecJson))]
                public Task<Outcome<Thing>> Member() => Act.Run();
            }
            """, "APILITE035");

        Assert.Equal(
            "Sec.Gated.Member ([McpTool(\"t.member\")]): the gate of model 'tenantId' has no id to ask about: the "
            + "tool declares no required argument of that model, typed as the host declared it",
            diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
