using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelGateDiagnosticsTests
{
    private const string Hook = "[Authorize]";

    private static string Member(string attributes, string route) =>
        attributes + "[Get(\"" + route + "\")] public Task A() => Task.CompletedTask;";

    private static string[] Messages(string members, string id, string attributes = "") =>
        [.. GateHost.Reported(GateHost.Run(members, attributes), id).Select(d => d.GetMessage())];

    [Fact(DisplayName = "APILITE002: a route that names two declared model tokens is refused, in the neutral words")]
    public void More_than_one_declared_token_is_refused()
    {
        var run = GateHost.Run(Member(Hook, "x/{orgId}/y/{projectId}"));

        var reported = Assert.Single(GateHost.Reported(run, "APILITE002"));
        Assert.Equal("Route names more than one declared model route token", reported.Descriptor.Title.ToString());
        Assert.Equal(
            "Route 'x/{orgId}/y/{projectId}' names more than one declared model route token; a route is asked about "
            + "one model. Keep the one this route is about (a child model rather than its parent, which is found "
            + "through ParentOf) and rename every other route parameter, with the action parameter bound from it, to "
            + "a name no model declares; ApiLite asks nothing about a renamed value, so check it in the action. An "
            + "[McpAccess] that names a renamed parameter keeps its Model and takes the new name as its Arg or IdArg.",
            reported.GetMessage());
    }

    [Theory(DisplayName = "APILITE002: one declared token, a declared and an undeclared token, or a controller that "
                          + "skips resource gates, is not refused")]
    [InlineData("x/{orgId}", "")]
    [InlineData("x/{other}/{projectId}", "")]
    [InlineData("x/{orgId}/y/{projectId}", "(SkipResourceGates = true)")]
    public void One_declared_token_is_not_refused(string route, string attributes)
    {
        Assert.Empty(Messages(Member(Hook, route), "APILITE002", attributes));
    }

    [Fact(DisplayName = "APILITE004: the gate of a model that has a parent, on a route that names no token of it, "
                        + "is refused once per action; a gate that runs is not")]
    public void An_inert_child_gate_is_refused()
    {
        var reported = Assert.Single(Messages(Member(Hook + "[ProjectEdit]", "x"), "APILITE004"));

        Assert.Equal(
            "Action 'A' (route 'x') carries the gate attribute [ProjectEdit] of a model that has a parent, but the "
            + "generated model gate does not run for it — the combined route names no route token of that model, "
            + "or the controller skips resource gates, or the action is not authenticated (no [Authorize], no "
            + "[RequirePermission], no [CurrentUser] parameter) — so NO gate is emitted at all, while the "
            + "attribute still reads as a gate",
            reported);
        Assert.Empty(Messages(Member(Hook + "[ProjectEdit]", "x/{projectId}"), "APILITE004"));
        Assert.Empty(Messages(Member(Hook + "[ProjectNamed(\"n\")]", "x/{projectId}"), "APILITE004"));
    }

    [Theory(DisplayName = "APILITE004: the model token of another model, no authentication and a controller that "
                          + "skips resource gates each leave the gate inert")]
    [InlineData("[Authorize][ProjectEdit]", "x/{orgId}", "")]
    [InlineData("[ProjectEdit]", "x/{projectId}", "")]
    [InlineData("[Authorize][ProjectEdit]", "x/{projectId}", "(SkipResourceGates = true)")]
    public void A_gate_that_cannot_run_is_refused(string attributes, string route, string controller)
    {
        Assert.Single(Messages(Member(attributes, route), "APILITE004", controller));
    }

    [Fact(DisplayName = "APILITE020: the gate of a model that has no parent, on a route that names no token of it, "
                        + "is refused; a gate that runs is not")]
    public void An_inert_root_gate_is_refused()
    {
        var reported = Assert.Single(Messages(Member(Hook + "[OrgAdmin]", "x"), "APILITE020"));

        Assert.Equal(
            "Action 'A' (route 'x') carries the gate attribute [OrgAdmin] of a model that has no parent, but the "
            + "generated model gate does not run for it — the combined route names no route token of that model, "
            + "or the controller skips resource gates, or the action is not authenticated (no [Authorize], no "
            + "[RequirePermission], no [CurrentUser] parameter) — so NO gate is emitted at all, while the "
            + "attribute still reads as a gate. This is the same class of failure as APILITE004 for a gate of a "
            + "child model.",
            reported);
        Assert.Empty(Messages(Member(Hook + "[OrgAdmin]", "x/{orgId}"), "APILITE020"));
        Assert.Empty(Messages(Member(Hook + "[OrgMember]", "x/{orgId}"), "APILITE020"));
    }

    [Fact(DisplayName = "APILITE020: the gate attribute is named as the host named its class, with the suffix "
                        + "Attribute left out when the class has it")]
    public void The_gate_is_named_as_its_class_is()
    {
        Assert.Contains("carries the gate attribute [OrgAuditor] of", Assert.Single(
            Messages(Member(Hook + "[OrgAuditor]", "x"), "APILITE020")));
        Assert.Contains("carries the gate attribute [OrgMember] of", Assert.Single(
            Messages(Member(Hook + "[OrgMember]", "x"), "APILITE020")));
    }

    [Fact(DisplayName = "APILITE004 and APILITE020 are reported once each for an action with three inert gates, and "
                        + "once for each of three actions")]
    public void Each_action_reports_each_kind_once()
    {
        var gates = Messages(Member(Hook + "[ProjectEdit][OrgAdmin][OrgMember]", "x"), "APILITE020");
        var children = Messages(Member(Hook + "[ProjectEdit][ProjectNamed(\"n\")]", "x"), "APILITE004");
        var actions = string.Join("\n", new[] { "a", "b", "c" }.Select(r =>
            "[Authorize][OrgAdmin][Get(\"" + r + "\")] public Task " + r.ToUpperInvariant() + "() => null!;"));

        Assert.Single(gates);
        Assert.Single(children);
        Assert.Equal(3, Messages(actions, "APILITE020").Length);
    }

    [Fact(DisplayName = "APILITE021: more than one gate attribute on an action is refused, in the neutral words")]
    public void Two_gates_on_one_action_are_refused()
    {
        var reported = Assert.Single(Messages(Member(Hook + "[OrgAdmin][OrgMember]", "x/{orgId}"), "APILITE021"));

        Assert.Equal(
            "Action 'A' (route 'x/{orgId}') carries more than one gate attribute. Exactly one gate substitutes for "
            + "the default question the generated model gate asks, never a composition of two or more — pick the "
            + "one gate this action actually needs. A gate whose host method already expresses a disjunction "
            + "inside its own single question is one gate; it is not a second arm to combine with another.",
            reported);
        Assert.Empty(Messages(Member(Hook + "[OrgAdmin]", "x/{orgId}"), "APILITE021"));
        Assert.Empty(Messages(Member(Hook, "x/{orgId}"), "APILITE021"));
        Assert.Single(Messages(Member(Hook + "[OrgAdmin][OrgMember][ProjectEdit]", "x/{orgId}"), "APILITE021"));
    }

    [Fact(DisplayName = "APILITE019: a permission that no model gate runs for is refused, in the neutral words")]
    public void A_permission_without_a_model_gate_is_refused()
    {
        var reported = Assert.Single(Messages(Member("[RequirePermission(\"p\")]", "x"), "APILITE019"));

        Assert.Equal(
            "Action 'A' (route 'x') requires permission 'p', but no declared model gate runs for it: the route "
            + "names no declared model route token, or the action is not authenticated, or the controller skips "
            + "resource gates. In a host that declares models a permission is treated as model-bound unless "
            + "assembly metadata Neemle.ApiLite.ModelFreePermissions.v1 lists it.",
            reported);
        Assert.Empty(Messages(Member("[RequirePermission(\"p\")]", "x/{orgId}"), "APILITE019"));
        Assert.Empty(Messages(Member("[RequirePermission(\"p\")]", "x/{projectId}"), "APILITE019"));
        Assert.Single(Messages(Member("[RequirePermission(\"p\")]", "x/{other}"), "APILITE019"));
    }

    [Fact(DisplayName = "APILITE040: a declared model token on an action that authenticates nobody is refused, in the "
                        + "neutral words; an undeclared token, or an authenticated action, is not")]
    public void An_open_model_route_is_refused()
    {
        var reported = Assert.Single(Messages(Member("", "x/{orgId}"), "APILITE040"));

        Assert.Equal(
            "Action 'A' (route 'x/{orgId}') names a declared model route token but does not authenticate: it has "
            + "no [Authorize], no [RequirePermission] and no [CurrentUser] parameter, so the model gate hook never "
            + "runs and any caller, signed in or not, reaches another model's data. Add [Authorize] (a class "
            + "[Authorize] counts) so the endpoint answers 401 first and the model check follows, or take the "
            + "token out of the route.",
            reported);
        Assert.Empty(Messages(Member("", "x/{other}"), "APILITE040"));
        Assert.Empty(Messages(Member(Hook, "x/{orgId}"), "APILITE040"));
        Assert.Single(Messages(Member("", "x/{projectId}"), "APILITE040"));
    }

    private const string Audit = "[RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")]";

    [Fact(DisplayName = "APILITE018: an audit on an action no gate of a root model runs for is refused with the "
                        + "neutral reason; with the token of a model that has no parent it is not")]
    public void An_audit_needs_a_model_gate()
    {
        var reported = Assert.Single(Messages(Member(Hook + Audit, "x"), "APILITE018"));

        Assert.Equal(
            "Action 'A' (route 'x') carries an invalid permission-denial audit declaration: the declaration "
            + "requires [RequirePermission] and an authenticated action whose route names a declared model route "
            + "token of a model that has no parent. The audit is part of the generated permission-denial branch, "
            + "so an ambiguous or provenance-free declaration is refused instead of compiling without the "
            + "promised audit.",
            reported);
        Assert.Empty(GateHost.Reported(
            GateHost.Run(Member(Hook + Audit, "x/{orgId}"), "", GateHost.Declarations + GateHost.DenialAudit),
            "APILITE018"));
        Assert.Single(Messages(Member(Hook + Audit, "x/{projectId}"), "APILITE018"));
        Assert.Single(Messages(Member(Hook + Audit, "x/{other}"), "APILITE018"));
        Assert.Single(Messages(Member(Hook + Audit, "x/{orgId}"), "APILITE018", "(SkipResourceGates = true)"));
    }

    [Theory(DisplayName = "[APIL-199] APILITE018: over models of the runtime tenant access a denial audit on a route "
                          + "that carries only the child token is refused, on the root token it is not")]
    [InlineData("s/{scopeId}", 1)]
    [InlineData("t/{tenantId}", 0)]
    [InlineData("x", 1)]
    public void A_runtime_access_host_audits_only_on_the_root_token(string route, int refused)
    {
        var declarations = TenantDeclarations.Access + (refused == 0 ? TenantDeclarations.DenialAudit : "");

        var run = GateHost.Run(Member(Hook + Audit, route), "", declarations);

        var reported = GateHost.Reported(run, "APILITE018");
        Assert.Equal(refused, reported.Length);
        Assert.All(reported, d => Assert.Contains(
            "of a model that has no parent", d.GetMessage(), StringComparison.Ordinal));
    }
}
