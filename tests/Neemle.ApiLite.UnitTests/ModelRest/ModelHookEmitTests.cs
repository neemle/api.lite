using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelHookEmitTests
{
    private const string Auth = "[Authorize]";

    private static string Member(string attributes, string route, string parameters) =>
        Auth + attributes + "[Get(\"" + route + "\")] public Task<IResult> A(" + parameters + ") => null!;";

    private static string Text(string members, string route,
        string declarations = ModelRestHosts.LeaseVibe, string types = ModelRestHosts.LeaseVibeTypes) =>
        ModelRestRun.Action(ModelRestRun.Endpoints(members, declarations, types), route);

    private static string Tenant(string attributes) =>
        Text(Member(attributes, "x/{tenantId}", "Guid tenantId"), "x/{tenantId}");

    private static string Scope(string attributes) =>
        Text(Member(attributes, "s/{scopeId}", "Guid scopeId"), "s/{scopeId}");

    private static int At(string text, string part)
    {
        var index = text.IndexOf(part, StringComparison.Ordinal);
        Assert.True(index >= 0, "not emitted: " + part);
        return index;
    }

    [Fact(DisplayName = "a route that names a declared model token asks the model's Reach, refuses 403 on false, "
                        + "stamps the id on the host facts member and only then reaches the action")]
    public void The_default_question_is_the_models_reach()
    {
        var text = Tenant("");

        var read = At(text, "var __rv_tenantId = global::System.Guid.TryParse(ctx.Request.RouteValues[\"tenantId\"]");
        var ask = At(text, "!await __tenantIdAccess.CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId)");
        var refuse = At(text, "global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx)");
        var stamp = At(text, "global::LvFacts.Of(ctx).TenantId = __tenantId;");
        var admit = At(text, "IAdmissionStage");
        var action = At(text, "__c.A(tenantId)");
        Assert.True(read < ask && ask < refuse && refuse < stamp && stamp < admit && admit < action);
        Assert.Contains("var tenantId = global::LvFacts.Of(ctx).TenantId!.Value;", text);
        Assert.Single(text.Split("CanAccessTenant", StringSplitOptions.None).Skip(1));
    }

    [Fact(DisplayName = "an action whose route names no declared token asks nothing and stamps nothing")]
    public void A_route_without_a_token_asks_nothing()
    {
        var text = Text(Auth + "[Get(\"plain\")] public Task<IResult> A() => null!;", "plain");

        Assert.DoesNotContain("LvAccess", text);
        Assert.DoesNotContain("LvFacts", text);
        Assert.DoesNotContain("CanAccess", text);
    }

    [Theory(DisplayName = "a declared gate attribute substitutes the Reach question, owner-style and member-style "
                          + "host methods alike, and passes its string argument when the host method takes one")]
    [InlineData("[LvOwner]", "TenantOwner(global::System.Guid.Parse(__uid), __tenantId)")]
    [InlineData("[LvMember]", "IsTenantMember(global::System.Guid.Parse(__uid), __tenantId)")]
    [InlineData("[LvKeyed(\"billing\")]", "TenantKeyed(global::System.Guid.Parse(__uid), __tenantId, \"billing\")")]
    public void A_gate_replaces_the_default_question(string gate, string call)
    {
        var text = Tenant(gate);

        Assert.Contains("!await __tenantIdAccess." + call, text);
        Assert.DoesNotContain("CanAccessTenant", text);
        Assert.Contains("global::LvFacts.Of(ctx).TenantId = __tenantId;", text);
    }

    [Fact(DisplayName = "a model with a parent runs ParentOf after its own gate, refuses 403 when it finds no parent, "
                        + "and stamps the parent id on the parent's facts member")]
    public void A_parent_is_read_after_the_gate_and_stamped()
    {
        var text = Scope("");

        var gate = At(text, "!await __scopeIdAccess.CanAccessScope(global::System.Guid.Parse(__uid), __scopeId)");
        var own = At(text, "global::LvFacts.Of(ctx).ScopeId = __scopeId;");
        var read = At(text, "var __scopeIdParent = await __scopeIdAccess.ScopeTenantId(__scopeId);");
        var refuse = At(text, "if (__scopeIdParent is null)");
        var stamp = At(text, "global::LvFacts.Of(ctx).TenantId = __scopeIdParent!.Value;");
        Assert.True(gate < own && own < read && read < refuse && refuse < stamp);
    }

    [Fact(DisplayName = "the permission is asked of the root model's declared Permission method with the root id, "
                        + "which a child route reads from its ParentOf")]
    public void The_permission_goes_to_the_root_model()
    {
        var root = Tenant("[RequirePermission(\"p.read\")]");
        var child = Scope("[RequirePermission(\"p.read\")]");

        Assert.Contains("TenantPermission(global::System.Guid.Parse(__uid), __tenantId, \"p.read\")", root);
        Assert.Contains("TenantPermission(global::System.Guid.Parse(__uid), __scopeIdParent!.Value, \"p.read\")", child);
        Assert.DoesNotContain("HasPermissionAsync", root + child);
        Assert.True(At(root, "IAdmissionStage") < At(root, "TenantPermission"));
    }

    private const string RootWithoutPermission = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant))]

        """;

    [Fact(DisplayName = "a root model with no Permission method sends the permission to the plain authorizer with the "
                        + "root id")]
    public void Without_a_root_method_the_plain_authorizer_is_asked()
    {
        var text = Text(
            Member("[RequirePermission(\"p.read\")]", "x/{tenantId}", "Guid tenantId"), "x/{tenantId}",
            RootWithoutPermission + ModelRestHosts.LeaseVibeFacts);

        Assert.Contains("IAuthorizer>().HasPermissionAsync(__uid, \"p.read\")", text);
        Assert.Contains("CanAccessTenant(global::System.Guid.Parse(__uid), __tenantId)", text);
        Assert.DoesNotContain("TenantPermission", text);
    }

    [Fact(DisplayName = "a permission that no model route carries goes to the plain authorizer with no id and no "
                        + "reference to the earlier facts type")]
    public void A_permission_with_no_model_is_plain()
    {
        var text = Text(
            Auth + "[RequirePermission(\"p.free\")][Get(\"plain\")] public Task<IResult> A() => null!;", "plain",
            ModelRestHosts.LeaseVibe
            + "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.ModelFreePermissions.v1\", \"p.free\")]\n");

        Assert.Contains("HasPermissionAsync(__uid, \"p.free\")", text);
        Assert.DoesNotContain("RequestFacts", text);
    }

    [Fact(DisplayName = "the denial audit calls the declared service with the parameters bound by name, the entity id "
                        + "and the attempted text, before the 403")]
    public void The_denial_audit_goes_through_the_declared_service()
    {
        var text = Text(
            Member(
                "[RequirePermission(\"p.read\")][AuditPermissionDenial(\"entity\", \"read\", EntityIdRouteParameter = \"id\")]",
                "x/{tenantId}/{id}", "Guid tenantId, Guid id"),
            "x/{tenantId}/{id}");

        Assert.Contains(
            "GetRequiredService<global::LvAudit>().Record(global::System.Guid.Parse(__uid), \"entity\", "
            + "__ea_id, \"read\", __tenantId);",
            text);
        Assert.DoesNotContain("GetValueOrDefault", text);
        var parse = At(text, "var __ev_id = global::System.Guid.TryParse(ctx.Request.RouteValues[\"id\"]");
        var refuse = At(text, "route parameter 'id' must be a valid guid");
        Assert.True(parse < refuse && refuse < At(text, "var __ea_id = __ev_id.Value;"));
        Assert.True(At(text, "var __ea_id = __ev_id.Value;") < At(text, "var __tenantId = "));
        Assert.True(At(text, "var __ea_id = __ev_id.Value;") < At(text, "LvAudit"));
        Assert.True(At(text, "LvAudit") < text.LastIndexOf("Forbidden().ExecuteAsync(ctx)", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "an audit parameter that names a model the route does not carry is passed the default of its type")]
    public void An_audit_parameter_of_another_model_gets_the_default()
    {
        var run = ModelRestRun.Run(
            "[Authorize][RequirePermission(\"p\")][AuditPermissionDenial(\"e\", \"a\")][Get(\"x/{orgId}\")] "
            + "public Task<IResult> A(string orgId) => null!;",
            ModelRestHosts.SecondModels, ModelRestHosts.SecondTypes);

        var text = ModelRestRun.Action(run.Text("ApiLite.Endpoints.g.cs"), "x/{orgId}");
        Assert.Contains("Record(global::System.Guid.Parse(__uid), \"e\", global::System.Guid.Empty, \"a\", __orgId, default);", text);
    }

    [Theory(DisplayName = "the id is read with the declared id type: Guid, string, int and long")]
    [InlineData("orgId", "string orgId", "var __orgId = ctx.Request.RouteValues[\"orgId\"]?.ToString() ?? \"\";")]
    [InlineData("projectId", "int projectId",
        "var __rv_projectId = global::System.Int32.TryParse("
        + "ctx.Request.RouteValues[\"projectId\"]?.ToString() ?? \"\", "
        + "global::System.Globalization.NumberStyles.Integer, "
        + "global::System.Globalization.CultureInfo.InvariantCulture, "
        + "out var __rt_projectId) ? __rt_projectId : (global::System.Int32?)null;")]
    [InlineData("jobId", "long jobId",
        "var __rv_jobId = global::System.Int64.TryParse("
        + "ctx.Request.RouteValues[\"jobId\"]?.ToString() ?? \"\", "
        + "global::System.Globalization.NumberStyles.Integer, "
        + "global::System.Globalization.CultureInfo.InvariantCulture, "
        + "out var __rt_jobId) ? __rt_jobId : (global::System.Int64?)null;")]
    public void The_id_type_decides_the_parse(string token, string parameter, string read)
    {
        var text = Text(
            Member("", "x/{" + token + "}", parameter), "x/{" + token + "}",
            ModelRestHosts.SecondModels, ModelRestHosts.SecondTypes);

        Assert.Contains(read, text);
        Assert.DoesNotContain("Guid.Parse(ctx.Request.RouteValues", text);
    }

    [Fact(DisplayName = "a route parameter of the declared id type binds from the facts member; a string id binds "
                        + "without Value")]
    public void A_route_parameter_binds_from_the_facts()
    {
        var text = Text(
            Member("", "x/{orgId}", "string orgId"), "x/{orgId}", ModelRestHosts.SecondModels,
            ModelRestHosts.SecondTypes);

        Assert.Contains("var orgId = global::OrgFacts.Of(ctx).OrgId!;", text);
    }

    [Fact(DisplayName = "a grandparent is read by the parent's own ParentOf and every id of the chain is stamped")]
    public void A_chain_of_three_stamps_every_level()
    {
        var text = Text(
            Member("", "x/{jobId}", "long jobId"), "x/{jobId}", ModelRestHosts.SecondModels, ModelRestHosts.SecondTypes);

        var job = At(text, "var __jobIdParent = await __jobIdAccess.ProjectOfJob(__jobId);");
        var project = At(text, "global::OrgFacts.Of(ctx).ProjectId = __jobIdParent!.Value;");
        var projectAccess = At(text, "var __projectIdAccess = ");
        var org = At(text, "var __projectIdParent = await __projectIdAccess.OrgOfProject(__jobIdParent!.Value);");
        var stamp = At(text, "global::OrgFacts.Of(ctx).OrgId = __projectIdParent!;");
        Assert.True(job < project && project < projectAccess && projectAccess < org && org < stamp);
    }

    [Fact(DisplayName = "a host that declares no facts type stamps nothing and binds the route parameter from the "
                        + "id it read")]
    public void Without_facts_nothing_is_stamped()
    {
        var text = Text(
            Member("", "x/{tenantId}", "Guid tenantId"), "x/{tenantId}", RootWithoutPermission,
            ModelRestHosts.LeaseVibeTypes);

        Assert.DoesNotContain("LvFacts", text);
        Assert.Contains("var tenantId = __tenantId;", text);
    }

    [Fact(DisplayName = "a declared model that has no host question asks nothing and a route of it still reads its id")]
    public void A_model_without_reach_asks_nothing()
    {
        var text = Text(
            Member("", "x/{tenantId}", "Guid tenantId"), "x/{tenantId}",
            "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(LvAccess), Permission = nameof(LvAccess.TenantPermission))]\n",
            ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("var __tenantId = ", text);
        Assert.DoesNotContain("LvAccess", text);
    }

    private const string TextRootWithoutPermission = """
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(OrgAccess), Reach = nameof(OrgAccess.OrgReach))]

        """;

    [Fact(DisplayName = "a root model whose id is not a Guid sends the permission to the plain authorizer with no id")]
    public void A_text_root_without_a_method_sends_no_id()
    {
        var text = Text(
            Member("[RequirePermission(\"p.read\")]", "x/{orgId}", "string orgId"), "x/{orgId}",
            TextRootWithoutPermission, ModelRestHosts.SecondTypes);

        Assert.Contains("IAuthorizer>().HasPermissionAsync(__uid, \"p.read\")", text);
    }

    private const string ChildWithoutReach = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(LvAccess), Parent = "tenantId",
            ParentOf = nameof(LvAccess.ScopeTenantId))]

        """;

    [Fact(DisplayName = "a child model with a ParentOf and no Reach asks nothing of its own and still reads its parent")]
    public void A_child_without_reach_reads_its_parent()
    {
        var text = Text(
            Member("", "s/{scopeId}", "Guid scopeId"), "s/{scopeId}", ChildWithoutReach, ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("var __scopeIdAccess = ", text);
        Assert.Contains("await __scopeIdAccess.ScopeTenantId(__scopeId);", text);
        Assert.DoesNotContain("CanAccessScope", text);
    }

    [Fact(DisplayName = "a model that declares no method still reads, stamps and binds its id when the host declares a "
                        + "facts type, and is left to the earlier hook when it does not")]
    public void A_model_without_methods_is_active_only_with_facts()
    {
        const string model = "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(LvAccess))]\n";
        var members = Member("", "x/{orgId}", "Guid orgId");

        var stamped = Text(members, "x/{orgId}", model + ModelRestHosts.LeaseVibeFacts.Replace("LvFacts", "OrgIdFacts"),
            ModelRestHosts.LeaseVibeTypes + OrgIdFacts);
        var inert = Text(members, "x/{orgId}", model, ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("global::OrgIdFacts.Of(ctx).OrgId = __orgId;", stamped);
        Assert.Contains("var orgId = global::OrgIdFacts.Of(ctx).OrgId!.Value;", stamped);
        Assert.DoesNotContain("OrgIdFacts", inert);
        Assert.Contains("var __rv_orgId = global::System.Guid.TryParse(ctx.Request.RouteValues[\"orgId\"]", inert);
    }

    private const string OrgIdFacts = """
        public sealed class OrgIdFacts
        {
            public Guid? OrgId { get; set; }
            public static OrgIdFacts Of(HttpContext ctx) => new();
        }

        """;

    [Fact(DisplayName = "an entity id that is the route parameter of the model token is the id the hook read; one "
                        + "of another parameter, or of a model whose id is not a Guid, is parsed from the route")]
    public void The_entity_id_binds_like_any_route_parameter()
    {
        var own = Text(
            Member(
                "[RequirePermission(\"p.read\")][AuditPermissionDenial(\"entity\", \"read\", EntityIdRouteParameter = \"tenantId\")]",
                "x/{tenantId}", "Guid tenantId"),
            "x/{tenantId}");
        var text = Text(
            Member(
                "[RequirePermission(\"p.read\")][AuditPermissionDenial(\"entity\", \"read\", EntityIdRouteParameter = \"id\")]",
                "x/{orgId}/{id}", "string orgId, Guid id"),
            "x/{orgId}/{id}", ModelRestHosts.SecondModels, ModelRestHosts.SecondTypes);

        Assert.Contains("\"entity\", global::LvFacts.Of(ctx).TenantId!.Value, \"read\", __tenantId);", own);
        Assert.Contains("\"entity\", __ea_id, \"read\"", text);
        Assert.Contains("var __ev_id = global::System.Guid.TryParse(ctx.Request.RouteValues[\"id\"]", text);
    }

    [Fact(DisplayName = "registration requires the services of a scope route and of a model that declares no Reach")]
    public void Registration_names_the_services_of_a_child_and_of_a_model_without_reach()
    {
        var child = Registered(
            Member("", "s/{scopeId}", "Guid scopeId"), ModelRestHosts.LeaseVibe, ModelRestHosts.LeaseVibeTypes);
        var permissionOnly = Registered(
            Member("", "x/{tenantId}", "Guid tenantId"),
            "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(LvAccess), Permission = nameof(LvAccess.TenantPermission))]\n",
            ModelRestHosts.LeaseVibeTypes);

        var permitted = Registered(
            Member("[RequirePermission(\"p.read\")]", "x/{tenantId}", "Guid tenantId"),
            "[assembly: ApiLiteModel(\"tenantId\", typeof(Guid), typeof(LvAccess), Permission = nameof(LvAccess.TenantPermission))]\n",
            ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("typeof(global::LvAccess)", child);
        Assert.DoesNotContain("ITenantAccess", child);
        Assert.DoesNotContain("LvAccess", permissionOnly);
        Assert.Contains("typeof(global::LvAccess)", permitted);
    }

    private static string Registered(string members, string declarations, string types)
    {
        var registration = ModelRestRun.Registration(members, declarations, types);
        return Normalized(registration);
    }

    private static string Normalized(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact(DisplayName = "registration requires the declared services of the models the routes carry, and the "
                        + "authorizer only where no root method answers the permission")]
    public void Registration_names_the_declared_services()
    {
        var text = Registered(
            Member("[RequirePermission(\"p.read\")][AuditPermissionDenial(\"e\", \"a\")]", "x/{tenantId}", "Guid tenantId"),
            ModelRestHosts.LeaseVibe, ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("typeof(global::LvAccess)", text);
        Assert.Contains("typeof(global::LvAudit)", text);
        Assert.DoesNotContain("ITenantAccess", text);
        Assert.DoesNotContain("IAuthorizer", text);
        Assert.DoesNotContain("IPermissionDenialAudit", text);
    }

    [Fact(DisplayName = "registration requires the authorizer and the declared audit service when the model declares "
                        + "no Permission method")]
    public void Registration_falls_back_to_the_runtime_services()
    {
        var text = Registered(
            Member("[RequirePermission(\"p.read\")][AuditPermissionDenial(\"e\", \"a\")]", "x/{tenantId}", "Guid tenantId"),
            RootWithoutPermission + TenantDeclarations.DenialAudit, ModelRestHosts.LeaseVibeTypes);

        Assert.Contains("typeof(global::LvAccess)", text);
        Assert.Contains("typeof(global::Neemle.ApiLite.IAuthorizer)", text);
        Assert.Contains("typeof(global::Neemle.ApiLite.IPermissionDenialAudit)", text);
        Assert.DoesNotContain("ITenantAccess", text);
    }

    [Fact(DisplayName = "a host with no models requires no access service")]
    public void A_host_without_models_requires_no_access_service()
    {
        var text = Registered(
            Auth + "[Get(\"plain\")] public Task<IResult> A() => null!;", "", ModelRestHosts.LeaseVibeTypes);

        Assert.DoesNotContain("ITenantAccess", text);
        Assert.DoesNotContain("LvAccess", text);
    }

    [Fact(DisplayName = "a model whose id type the generators cannot read is dropped with a declaration diagnostic")]
    public void An_unreadable_id_type_is_refused()
    {
        var run = ModelRestRun.Run(
            Member("", "x/{tenantId}", "decimal tenantId"),
            "[assembly: ApiLiteModel(\"tenantId\", typeof(decimal), typeof(LvAccess))]\n", ModelRestHosts.LeaseVibeTypes);

        var reported = Assert.Single(run.Diagnostics, d => d.Id == "APILITE055");
        Assert.Contains("has the id type 'decimal', which the generators read only as Guid, string, int or long",
            reported.GetMessage());
        Assert.DoesNotContain("LvAccess", run.Text("ApiLite.Endpoints.g.cs"));
    }
}
