using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelAuditConditionTests
{
    private const string Audit = "[RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")]";

    private const string Plain = ModelRestHosts.LeaseVibeModels + ModelRestHosts.LeaseVibeGates + ModelRestHosts.LeaseVibeFacts;

    private const string RootOrg = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant))]

        """;

    private const string RootScope = """
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessScope))]

        """;

    private const string UnaskedRoot = """
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(LvAccess))]

        """;

    private const string RootText = """
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(OrgAccess), Reach = nameof(OrgAccess.OrgReach))]

        """;

    private const string ScopeAudit = """
        [assembly: ApiLiteDenialAudit(typeof(ScopeOnlyAudit), nameof(ScopeOnlyAudit.Record))]

        """;

    private const string NeedsAHook =
        "the declaration requires [RequirePermission] and an authenticated action whose route names a declared "
        + "model route token of a model that has no parent";

    private const string Scope =
        "the route names a model token whose hook leaves no id the runtime audit record can carry; declare "
        + "[assembly: ApiLiteDenialAudit], which binds the ids it needs by name";

    private const string Text =
        "the id of the model that has no parent is not a Guid, which the runtime audit record carries; declare "
        + "[assembly: ApiLiteDenialAudit], which binds the ids it needs by name";

    private static string[] Reasons(
        string declarations, string route, string parameter, string attributes = "", string audit = Audit)
    {
        var run = ModelRestRun.Run(
            "[Authorize]" + audit + "[Get(\"" + route + "\")] public Task A(" + parameter + ") => Task.CompletedTask;",
            declarations, ModelRestHosts.LeaseVibeTypes + ModelRestHosts.SecondTypes, attributes);
        return [.. run.Diagnostics.Where(d => d.Id == "APILITE018").Select(d => d.GetMessage())];
    }

    private static string Message(string reason) =>
        "Action 'A' (route '" + "ROUTE" + "') carries an invalid permission-denial audit declaration: " + reason
        + ". The audit is part of the generated permission-denial branch, so an ambiguous or provenance-free "
        + "declaration is refused instead of compiling without the promised audit.";

    private static void Refused(string[] reasons, string route, string reason) =>
        Assert.Equal([Message(reason).Replace("ROUTE", route)], reasons);

    [Fact(DisplayName = "APILITE018: with no audit service declared, the configured root token and a root token "
                        + "that is no configured token are not refused")]
    public void A_root_token_without_a_declared_audit_is_accepted()
    {
        Assert.Empty(Reasons(Plain, "x/{tenantId}", "Guid tenantId"));
        Assert.Empty(Reasons(RootOrg + ModelRestHosts.LeaseVibeFacts, "x/{orgId}", "Guid orgId"));
    }

    [Fact(DisplayName = "APILITE018: with no audit service declared, a route that carries only the child token, or "
                        + "the token of a root model that asks nothing, is refused with a reason that says so")]
    public void A_child_or_unasked_root_token_without_a_declared_audit_is_refused()
    {
        Refused(Reasons(Plain, "x/{scopeId}", "Guid scopeId"), "x/{scopeId}", NeedsAHook);
        Refused(Reasons(UnaskedRoot, "x/{scopeId}", "Guid scopeId"), "x/{scopeId}", Scope);
    }

    [Fact(DisplayName = "APILITE018: with an audit service declared, any declared token of an authenticated action "
                        + "with a permission is accepted, root or child")]
    public void A_declared_audit_accepts_every_model_route()
    {
        Assert.Empty(Reasons(ModelRestHosts.LeaseVibe, "x/{tenantId}", "Guid tenantId"));
        Assert.Empty(Reasons(ModelRestHosts.LeaseVibe, "x/{scopeId}", "Guid scopeId"));
        Assert.Empty(Reasons(RootScope + ScopeAudit, "x/{scopeId}", "Guid scopeId"));
        Assert.Empty(Reasons(UnaskedRoot + ScopeAudit, "x/{scopeId}", "Guid scopeId"));
    }

    [Fact(DisplayName = "APILITE018: with no audit service declared, a root model whose id is not a Guid is refused; "
                        + "with one declared it is not")]
    public void A_text_id_needs_a_declared_audit()
    {
        Refused(Reasons(RootText, "x/{orgId}", "string orgId"), "x/{orgId}", Text);
        Assert.Empty(Reasons(
            RootText + "[assembly: ApiLiteDenialAudit(typeof(TextAudit), nameof(TextAudit.Record))]\n",
            "x/{orgId}", "string orgId", audit: Audit));
    }

    [Fact(DisplayName = "APILITE018: an action without [RequirePermission], without a model token or on a controller "
                        + "that skips resource gates is refused, and the last one says why")]
    public void The_hook_arms_are_refused_with_their_reasons()
    {
        Refused(
            Reasons(ModelRestHosts.LeaseVibe, "x/{tenantId}", "Guid tenantId", audit: "[AuditPermissionDenial(\"e\", \"a\")]"),
            "x/{tenantId}", NeedsAHook);
        Refused(Reasons(ModelRestHosts.LeaseVibe, "x", ""), "x", NeedsAHook);
        Refused(
            Reasons(ModelRestHosts.LeaseVibe, "x/{tenantId}", "Guid tenantId", "(SkipResourceGates = true)"),
            "x/{tenantId}", NeedsAHook + "; the controller skips resource gates, so no model hook runs for it");
    }
}
