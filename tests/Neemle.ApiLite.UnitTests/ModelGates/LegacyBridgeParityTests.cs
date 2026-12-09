using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class LegacyBridgeParityTests
{
    private const string Members = """
        [Authorize] [Get("t/{tenantId}")] public Task<IResult> Plain(Guid tenantId) => null!;
        [Authorize] [RequireTenantOwner] [Get("o/{tenantId}")] public Task<IResult> Owner(Guid tenantId) => null!;
        [Authorize] [RequireTenantMember] [Get("m/{tenantId}")] public Task<IResult> Member(Guid tenantId) => null!;
        [Authorize] [RequireTenantOwnerOrPermission("k.x")] [Get("e/{tenantId}")]
        public Task<IResult> Either(Guid tenantId) => null!;
        [Authorize] [RequireScopeMutate] [Get("s/{scopeId}")] public Task<IResult> Mutate(Guid scopeId) => null!;
        """;

    private const string Declared = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.OrgReach))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(GateAccess), Reach = nameof(GateAccess.ProjectReach),
            Parent = "tenantId", ParentOf = nameof(GateAccess.OrgOfProject))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerAttribute), Model = "tenantId",
            Method = nameof(GateAccess.OrgAdmin))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantMemberAttribute), Model = "tenantId",
            Method = nameof(GateAccess.OrgMember))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireTenantOwnerOrPermissionAttribute), Model = "tenantId",
            Method = nameof(GateAccess.ProjectNamed))]
        [assembly: ApiLiteGate(typeof(Neemle.ApiLite.RequireScopeMutateAttribute), Model = "scopeId",
            Method = nameof(GateAccess.ProjectEdit))]

        """;

    private static string Endpoints(string declarations)
    {
        var run = GateHost.Run(Members, "", declarations);
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return Regex.Replace(run.Text("ApiLite.Endpoints.g.cs"), "Gated[0-9a-f]{32}", "Gated");
    }

    [Fact(DisplayName = "a host that declares the earlier runtime types as its models and gates gets the calls of "
                        + "its own host methods where a host with no declaration gets the runtime ones")]
    public void Declared_runtime_types_emit_the_host_calls_the_bridge_emits_as_runtime_calls()
    {
        var bridge = Endpoints("");
        var declared = Endpoints(Declared);

        Assert.Contains("IsTenantMember", bridge);
        Assert.Contains("CanMutateScope", bridge);
        Assert.Contains("HasPermission", bridge);
        foreach (var call in new[]
                 { "OrgReach", "OrgOfProject", "OrgAdmin", "OrgMember", "ProjectNamed", "ProjectEdit" })
            Assert.Contains("." + call + "(", declared);
        Assert.DoesNotContain("ITenantAccess", declared);
    }
}
