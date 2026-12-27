using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-178 (Generator, unit stage): the services an MCP host registration names for a tool, by what the tool declares.
// A tool that declares a model asks that model's host service; a tool that declares none, or declares itself Unscoped,
// asks only the authenticator. The set is read off the generated registration and compared whole.
[Trait("Layer", "Unit")]
public sealed class RegistrationRequirementTests
{
    // The `typeof(...)` services of the registration, sorted, joined; the generic and nested forms do not occur here.
    private static string Services(ModelMcpRun.Built built) =>
        string.Join(",", Regex.Matches(built.RegistrationText, @"typeof\(\s*global::([\w.]+)\s*\)", RegexOptions.None,
                TimeSpan.FromSeconds(10))
            .Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));

    private static ModelMcpRun.Built Build(bool declaring, string access)
    {
        var tools = $$"""
            public class Tooling
            {
                [Authorize]
                {{access}}
                [McpTool("t", Description = "d", Mask = "Masked", {{ModelMcpRun.Tool}})]
                public Task<Outcome<Thing>> Go(Guid tenantId) => Act.Run();
            }
            """;
        return ModelMcpRun.Compile(declaring ? ModelMcpHosts.Source(tools) : ModelMcpRun.Free(tools));
    }

    [Theory(DisplayName = "an authenticated tool that declares a model asks that model's service and the authenticator, "
                          + "and one that declares none, is unscoped or sits on a host that declares no model asks "
                          + "only the authenticator, beside the denial audit every host of a declaring project needs")]
    [InlineData(true, "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")]",
        "MmAccess,MmAudit,Neemle.ApiLite.IAuthenticator", "")]
    [InlineData(true, "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"tenantId\")]",
        "MmAccess,MmAudit,Neemle.ApiLite.IAuthenticator", "")]
    [InlineData(true, "", "MmAudit,Neemle.ApiLite.IAuthenticator", "APILITE022")]
    [InlineData(false, "", "Neemle.ApiLite.IAuthenticator", "")]
    [InlineData(true, "[McpAccess(McpAccessClass.Unscoped, Reason = \"nothing to ask\")]",
        "MmAudit,Neemle.ApiLite.IAuthenticator", "")]
    public void A_declared_model_asks_its_service(bool declaring, string access, string services, string refused)
    {
        var built = Build(declaring, access);

        Assert.Equal(services, Services(built));
        Assert.Equal(
            refused, string.Join(",", built.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id)));
        Assert.DoesNotContain("ITenantAccess", built.RegistrationText, StringComparison.Ordinal);
    }
}
