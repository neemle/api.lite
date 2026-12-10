// TRANSITIONAL: APIL-199 deletes this directory
//
// APIL-195 (T6d3) LegacyCoveragePin (ruling 5e6955ee on APIL-198). The unit gate is 100% of Generator, Runtime and Runner and
// cannot be edited. The rows this batch retired or rewrote were the last drivers of three Legacy-only spots of src; the
// unit coverage-gaps log of this branch named exactly these, and each pin below is a verbatim copy from origin/main of the
// smallest row that closes its spot. APIL-199 deletes the Legacy lines and this directory together.
//
//   src spot named by the gaps log                                                  Pin row (origin/main row it copies)
//   Neemle.ApiLite.Runtime/McpHost.cs:43-47, branches :43 (0/2)                     Pin_the_default_host_refuses_a_bound_tool_and_admits_a_tenant_free_one
//                                                                                   (RegistrationSeamTests.The_default_host_refuses_tenant_free_tools)
//   Neemle.ApiLite.Generator/McpToolGenerator.cs:2518-2519, branches :2516 (1/2)    Pin_an_earlier_declaration_keeps_its_rules_for_the_whole_host
//                                                                                   (ModelMcpDeclarationTests.An_earlier_declaration_keeps_its_rules_for_the_whole_host)
//   Neemle.ApiLite.Generator/RegistrationGenerator.cs:285, branches (3/4)           Pin_a_null_tenant_argument_names_no_tenant_access
//                                                                                   (RegistrationRequirementTests, the TenantArg = null InlineData: the isinst-false branch of the Declares predicate)
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class LegacyCoveragePinApil195Tests
{
    [Fact(DisplayName = "[APIL-195 pin] a Bound or Resolved tool is refused by the default McpHost until the host admits tenants")]
    public async Task Pin_the_default_host_refuses_a_bound_tool_and_admits_a_tenant_free_one()
    {
        var refusal = await new Refusing().Admit(McpTenancyClass.Bound);
        Assert.NotNull(refusal);
        Assert.Contains("AdmitTenancy", refusal, StringComparison.Ordinal);
        Assert.Null(await new Refusing().Admit(McpTenancyClass.TenantFree));
    }

    private sealed class Refusing : McpHost
    {
        public Task<string?> Admit(McpTenancyClass scope) =>
            AdmitTenancy(new ServiceCollection().BuildServiceProvider(), "1", Guid.Empty, scope, null, null, null, null);
    }

    private const string Mask = "Mask = \"Masked\", " + ModelMcpRun.Tool;

    private const string Mixed = """
        [Authorize]
        public class MixedTools
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "an earlier declaration")]
            [McpTool("mixed.declared", Description = "declared", {MASK})]
            public Task<Outcome<Thing>> Declared() => Act.Run();

            [McpTool("mixed.plain", Description = "plain", {MASK})]
            public Task<Outcome<Thing>> Plain() => Act.Run();
        }
        """;

    [Fact(DisplayName = "[APIL-195 pin] a host that still writes [McpTenancy] on one tool holds every tool to a declaration, as before")]
    public void Pin_an_earlier_declaration_keeps_its_rules_for_the_whole_host()
    {
        var built = ModelMcpRun.Compile(ModelMcpRun.Free(Mixed.Replace("{MASK}", Mask, StringComparison.Ordinal)));

        Assert.Equal(
            "Mm.MixedTools.Plain ([McpTool(\"mixed.plain\")]): the tool carries no access declaration. Declare "
            + "Bound, Resolved or Unscoped; an unclassified tool is refused, never defaulted.",
            ModelMcpRun.Message(built, "APILITE022"));
        Assert.Contains("MixedDeclaredTool", built.Tools, StringComparison.Ordinal);
    }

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

    [Theory(DisplayName = "[APIL-195 pin] an authenticated tool that names a tenant or a scope asks the tenant access, and one that "
                          + "names none, an empty name or a null name asks only the authenticator")]
    [InlineData("[McpTenancy(McpTenancyClass.Bound, TenantArg = null)]", false)]
    public void Pin_a_null_tenant_argument_names_no_tenant_access(string tenancy, bool asks)
    {
        var text = Registration(tenancy);

        Assert.Contains("typeof(global::Neemle.ApiLite.IAuthenticator)", text, StringComparison.Ordinal);
        Assert.Equal(asks, text.Contains("typeof(global::Neemle.ApiLite.ITenantAccess)", StringComparison.Ordinal));
    }
}
