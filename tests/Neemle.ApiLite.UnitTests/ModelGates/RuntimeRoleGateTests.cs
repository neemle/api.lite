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

    private static Diagnostic Refused(string gate, string token, string declarations) =>
        Assert.Single(
            GateHost.Run(Member(gate, token), "", declarations).Diagnostics,
            d => d.Severity == DiagnosticSeverity.Error);

    [Theory(DisplayName = "a declaring host that declares the token but not the gate still gets the check of the "
                          + "runtime role attribute, byte for byte as a host with no declaration does")]
    [InlineData("[RequireTenantOwner]", "tenantId", "TenantOwner")]
    [InlineData("[RequireTenantMember]", "tenantId", "IsTenantMember")]
    [InlineData("[RequireTenantOwnerOrPermission(\"k.x\")]", "tenantId", "\"k.x\"")]
    [InlineData("[RequireScopeMutate]", "scopeId", "CanMutateScope")]
    public void A_declared_token_keeps_the_runtime_check(string gate, string token, string check)
    {
        var declaring = Endpoints(Member(gate, token), BothTokens);

        Assert.Contains(check, declaring);
        Assert.Equal(Endpoints(Member(gate, token), ""), declaring);
    }

    [Theory(DisplayName = "a declaring host that did not declare the token of a runtime role attribute is refused, "
                          + "as a gate of a root model or, for the scope gate, of a child model")]
    [InlineData("[RequireTenantOwner]", "tenantId", "APILITE020", "[RequireTenantOwner]")]
    [InlineData("[RequireTenantMember]", "tenantId", "APILITE020", "[RequireTenantMember]")]
    [InlineData("[RequireTenantOwnerOrPermission(\"k.x\")]", "tenantId", "APILITE020",
        "[RequireTenantOwnerOrPermission]")]
    [InlineData("[RequireScopeMutate]", "scopeId", "APILITE004", "[RequireScopeMutate]")]
    public void An_undeclared_token_is_refused(string gate, string token, string id, string named)
    {
        var reported = Refused(gate, token, GateHost.Models);

        Assert.Equal(id, reported.Id);
        Assert.Contains("carries the gate attribute " + named + " of", reported.GetMessage());
    }

    [Fact(DisplayName = "the scope gate on a host that declares the root token and no scope model is refused as a "
                        + "gate of a child model")]
    public void The_scope_gate_without_a_scope_model_is_refused()
    {
        Assert.Equal("APILITE004", Refused("[RequireScopeMutate]", "scopeId", RootToken).Id);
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

    [Theory(DisplayName = "with both route tokens off, or both configured to one name, an inert tenant role gate is "
                          + "refused as a gate of a root model and the scope gate as a gate of a child model")]
    [InlineData("none", "[RequireTenantOwner]", "APILITE020")]
    [InlineData("none", "[RequireTenantMember]", "APILITE020")]
    [InlineData("none", "[RequireTenantOwnerOrPermission(\"k.x\")]", "APILITE020")]
    [InlineData("none", "[RequireScopeMutate]", "APILITE004")]
    [InlineData("id", "[RequireTenantOwner]", "APILITE020")]
    [InlineData("id", "[RequireTenantMember]", "APILITE020")]
    [InlineData("id", "[RequireTenantOwnerOrPermission(\"k.x\")]", "APILITE020")]
    [InlineData("id", "[RequireScopeMutate]", "APILITE004")]
    public void Two_models_under_one_token_leave_the_attribute_to_say_its_kind(string both, string gate, string id)
    {
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteTenantRouteToken"] = both,
            ["build_property.ApiLiteScopeRouteToken"] = both,
        });

        var run = GeneratorCompileHarness.Run(
            GateHost.Compile(Member(gate, "tenantId"), "", ""), properties, new ApiGenerator());

        Assert.Equal(id, Assert.Single(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error).Id);
    }

    [Fact(DisplayName = "a gate the host declares for a runtime role attribute wins over the runtime one; the other "
                        + "three are carried beside it, and no model is added")]
    public void The_host_declaration_of_a_runtime_attribute_wins()
    {
        var compilation = GateHost.Compile("", "", GateHost.Models
            + "[assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerAttribute), Model = \"orgId\",\n"
            + "    Method = nameof(GateAccess.OrgAdmin))]\n");

        var effective = LegacyDeclarations.Effective(ModelDeclarations.Read(compilation), ApiLiteBindings.Default);

        Assert.Equal(
            [
                (Prefix + "TenantOwnerAttribute", "orgId"),
                (Prefix + "TenantMemberAttribute", "tenantId"),
                (Prefix + "TenantOwnerOrPermissionAttribute", "tenantId"),
                (Prefix + "ScopeMutateAttribute", "scopeId"),
            ],
            effective.Gates.Select(g => (g.Attribute, g.Model)).ToArray());
        Assert.Equal(["orgId", "projectId"], effective.Models.Select(m => m.Token).ToArray());
    }
}
