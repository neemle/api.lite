using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RuntimeRoleGateTests
{
    private const string RootToken = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.OrgReach))]

        """;

    private const string BothTokens = RootToken + """
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.ProjectReach),
            Parent = "tenantId", ParentOf = nameof(GateAccess.OrgOfProject))]

        """;

    private const string Prefix = "Neemle.ApiLite.Require";

    private static string Member(string gate, string token) =>
        "[Authorize] " + gate + " [Get(\"x/{" + token + "}\")] public Task<IResult> A(Guid " + token + ") => null!;";

    private static string Endpoints(string member, string declarations)
    {
        var run = GateHost.Run(member, "", declarations);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return Regex.Replace(run.Text("ApiLite.Endpoints.g.cs"), "Gated[0-9a-f]{32}", "Gated");
    }

    [Theory(DisplayName = "[APIL-199] a runtime role attribute the host declares no gate for is no gate: the endpoint "
                          + "is the one the member without it gives, and nothing is reported")]
    [InlineData("[RequireTenantOwner]", "tenantId")]
    [InlineData("[RequireTenantMember]", "tenantId")]
    [InlineData("[RequireTenantOwnerOrPermission(\"k.x\")]", "tenantId")]
    [InlineData("[RequireScopeMutate]", "scopeId")]
    public void An_undeclared_runtime_attribute_is_no_gate(string gate, string token)
    {
        Assert.Equal(Endpoints(Member("", token), BothTokens), Endpoints(Member(gate, token), BothTokens));
    }

    private static string Redeclared(string attribute, string token, string method) =>
        BothTokens + "[assembly: ApiLiteGate(typeof(" + Prefix + attribute + "Attribute), Model = \"" + token
        + "\",\n    Method = nameof(GateAccess." + method + "))]\n";

    [Theory(DisplayName = "a runtime role attribute the host declares for the other token calls the host method it "
                          + "was declared with")]
    [InlineData("[RequireTenantOwner]", "TenantOwner", "scopeId", "OrgAdmin")]
    [InlineData("[RequireTenantMember]", "TenantMember", "scopeId", "OrgAdmin")]
    [InlineData("[RequireTenantOwnerOrPermission(\"k.x\")]", "TenantOwnerOrPermission", "scopeId", "ProjectNamed")]
    [InlineData("[RequireScopeMutate]", "ScopeMutate", "tenantId", "OrgAdmin")]
    public void A_runtime_gate_declared_on_the_other_token_calls_the_host_method(
        string gate, string attribute, string token, string method)
    {
        var text = Endpoints(Member(gate, token), Redeclared(attribute, token, method));

        Assert.Contains("." + method + "(", text);
        Assert.DoesNotContain("ITenantAccess", text);
    }

    [Theory(DisplayName = "a runtime role attribute the host declares for its own token calls the host method it was "
                          + "declared with")]
    [InlineData("[RequireTenantOwner]", "TenantOwner", "tenantId", "OrgAdmin")]
    [InlineData("[RequireTenantMember]", "TenantMember", "tenantId", "OrgAdmin")]
    [InlineData("[RequireTenantOwnerOrPermission(\"k.x\")]", "TenantOwnerOrPermission", "tenantId", "ProjectNamed")]
    [InlineData("[RequireScopeMutate]", "ScopeMutate", "scopeId", "OrgAdmin")]
    public void A_runtime_gate_declared_on_its_own_token_calls_the_host_method(
        string gate, string attribute, string token, string method)
    {
        var text = Endpoints(Member(gate, token), Redeclared(attribute, token, method));

        Assert.Contains("." + method + "(", text);
        Assert.DoesNotContain("ITenantAccess", text);
    }
}
