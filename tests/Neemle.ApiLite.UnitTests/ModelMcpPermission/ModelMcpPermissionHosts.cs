namespace Neemle.ApiLite.Tests;

internal static class ModelMcpPermissionHosts
{
    internal const string Declarations = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(PmRootAccess),
            Reach = nameof(PmRootAccess.CanAccessTenant), Permission = nameof(PmRootAccess.TenantPermission),
            Resolve = nameof(PmRootAccess.TenantResolve))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(PmAccess), Reach = nameof(PmAccess.CanAccessScope),
            Parent = "tenantId", ParentOf = nameof(PmAccess.TenantOfScope))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(PmAccess), Reach = nameof(PmAccess.OrgReach))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(PmAccess), Reach = nameof(PmAccess.ProjectReach),
            Parent = "orgId", ParentOf = nameof(PmAccess.OrgOfProject))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(PmAccess))]
        [assembly: ApiLiteFacts(typeof(PmFacts))]
        [assembly: ApiLiteDenialAudit(typeof(PmAudit), nameof(PmAudit.Record))]

        """;

    internal const string Types = """
        public static class PmLog
        {
            public static readonly List<string> Entries = [];
            public static readonly HashSet<string> Denied = [];
            public static string? RefuseStageWhen;
            public static readonly Dictionary<Guid, Guid?> ScopeTenants = [];
            public static Guid? TenantOfScope;
            public static string? OrgOfProject;
            public static Guid? Resolved;

            public static Task<bool> Ask(string call)
            {
                Entries.Add(call);
                return Task.FromResult(!Denied.Contains(call));
            }

            public static void Reset()
            {
                Entries.Clear();
                Denied.Clear();
                ScopeTenants.Clear();
                RefuseStageWhen = null;
                TenantOfScope = Guid.Parse("11111111-1111-1111-1111-111111111111");
                OrgOfProject = "acme";
                Resolved = Guid.Parse("11111111-1111-1111-1111-111111111111");
            }
        }

        public sealed class PmFacts
        {
            private static readonly object Key = new();

            public Guid? TenantId { get; set; }
            public Guid? ScopeId { get; set; }
            public string? OrgId { get; set; }
            public int? ProjectId { get; set; }
            public Guid? NoteId { get; set; }

            public static PmFacts Of(HttpContext ctx)
            {
                if (ctx.Items.TryGetValue(Key, out var stored) && stored is PmFacts facts) return facts;
                var created = new PmFacts();
                ctx.Items[Key] = created;
                return created;
            }

            public override string ToString() =>
                $"t={TenantId};s={ScopeId};o={OrgId};p={ProjectId};n={NoteId}";
        }

        public sealed class PmStage : IAdmissionStage
        {
            public ValueTask<bool> AdmitAsync(HttpContext ctx)
            {
                var facts = PmFacts.Of(ctx).ToString();
                PmLog.Entries.Add("stage:" + facts);
                return ValueTask.FromResult(facts != PmLog.RefuseStageWhen);
            }
        }

        public sealed class PmRootAccess
        {
            public Task<bool> CanAccessTenant(Guid caller, Guid id) => PmLog.Ask("reach-tenant:" + id);

            public Task<bool> TenantPermission(Guid caller, Guid id, string permission) =>
                PmLog.Ask("permission-tenant:" + id + ":" + permission);

            public Task<Guid?> TenantResolve(string kind, string idValue)
            {
                PmLog.Entries.Add("resolve:" + kind + ":" + idValue);
                return Task.FromResult(PmLog.Resolved);
            }
        }

        public sealed class PmAccess
        {
            public Task<bool> CanAccessScope(Guid caller, Guid id) => PmLog.Ask("reach-scope:" + id);
            public Task<bool> OrgReach(Guid caller, string id) => PmLog.Ask("reach-org:" + id);
            public Task<bool> ProjectReach(Guid caller, int id) => PmLog.Ask("reach-project:" + id);

            public Task<Guid?> TenantOfScope(Guid id)
            {
                PmLog.Entries.Add("parent-scope:" + id);
                return Task.FromResult(
                    PmLog.ScopeTenants.TryGetValue(id, out var tenant) ? tenant : PmLog.TenantOfScope);
            }

            public Task<string?> OrgOfProject(int id)
            {
                PmLog.Entries.Add("parent-project:" + id);
                return Task.FromResult(PmLog.OrgOfProject);
            }
        }

        public sealed class PmAuthorizer : IAuthorizer
        {
            public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
            {
                PmLog.Entries.Add("authorizer:" + permission + ":" + tenantId);
                return Task.FromResult(!PmLog.Denied.Contains("authorizer:" + permission));
            }
        }

        public sealed class PmAudit
        {
            public async Task Record(
                string orgId, Guid actor, int projectId, string attempted, Guid scopeId, string entityType,
                Guid tenantId, Guid entityId)
            {
                await Task.Delay(100);
                PmLog.Entries.Add(
                    $"audit:{actor}:{entityType}:{entityId}:{attempted}:"
                    + $"t={tenantId};s={scopeId};o={orgId};p={projectId}");
            }
        }

        """;

    private const string Tools = """
        [Authorize]
        public class PmTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("f.tenant", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FTenant(Guid tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("f.scope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FScope(Guid scopeId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b")]
            [McpTool("f.two", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FTwo(Guid a, Guid b) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a", AbsentReason = "all")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b", AbsentReason = "all")]
            [McpTool("f.twoopt", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FTwoOptional(Guid? a, Guid? b) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "all")]
            [McpTool("f.opt", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FOptional(Guid? tenantId) => Act.Run();

            [McpAccess(McpAccessClass.Unscoped, Reason = "user level")]
            [McpTool("f.none", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FNone() => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("f.project", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FProject(int p) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
            [McpTool("f.note", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FNote(Guid noteId) => Act.Run();

            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("f.mixed", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FMixed(Guid tenantId, string orgId) => Act.Run();

            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("f.resolved", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FResolved(Guid id) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("p.tenant", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PTenant(Guid tenantId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "ws")]
            [McpTool("p.text", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PText(string ws) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("p.scope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PScope(Guid scopeId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "b")]
            [McpTool("p.scopes", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PScopes(Guid a, Guid b) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b")]
            [McpTool("p.two", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PTwo(Guid a, Guid b) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "c")]
            [McpTool("p.three", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PThree(Guid a, Guid b, Guid c) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("p.tenantscope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PTenantScope(Guid tenantId, Guid scopeId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("p.mixed", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PMixed(Guid tenantId, string orgId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("p.org", Description = "d", {MASK})]
            public Task<Outcome<Thing>> POrg(string orgId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "p")]
            [McpTool("p.project", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PProject(int p) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "noteId", Arg = "noteId")]
            [McpTool("p.note", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PNote(Guid noteId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "user level")]
            [McpTool("p.none", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PNone() => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "all")]
            [McpTool("p.opt", Description = "d", {MASK})]
            public Task<Outcome<Thing>> POptional(Guid? tenantId) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a", AbsentReason = "all")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b", AbsentReason = "all")]
            [McpTool("p.twoopt", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PTwoOptional(Guid? a, Guid? b) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
            [McpTool("p.resolved", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PResolved(Guid id) => Act.Run();

            [RequirePermission("items.write")]
            [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "item")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("a.tenant", Description = "d", {MASK})]
            public Task<Outcome<Thing>> ATenant(Guid tenantId, Guid item) => Act.Run();

            [RequirePermission("items.write")]
            [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "item")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("a.scope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> AScope(Guid scopeId, Guid item) => Act.Run();

            [RequirePermission("items.write")]
            [AuditPermissionDenial("item", "write")]
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("a.mixed", Description = "d", {MASK})]
            public Task<Outcome<Thing>> AMixed(Guid tenantId, string orgId) => Act.Run();
        }

        public class PmOpenTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
            [McpTool("f.public", Description = "d", {MASK})]
            public Task<Outcome<Thing>> FPublic(Guid tenantId) => Act.Run();
        }
        """;

    private const string ScopeOnly = """
        [Authorize]
        public class PmScopeOnly
        {
            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
            [McpTool("p.scope", Description = "d", {MASK})]
            public Task<Outcome<Thing>> PScope(Guid scopeId) => Act.Run();
        }
        """;

    private const string Mask = "Mask = \"Masked\", " + ModelMcpRun.Tool;

    internal static string Source(string declarations = Declarations) =>
        ModelMcpRun.Source(Tools.Replace("{MASK}", Mask, StringComparison.Ordinal), declarations, Types);

    internal static string ScopeOnlySource() =>
        ModelMcpRun.Source(ScopeOnly.Replace("{MASK}", Mask, StringComparison.Ordinal), Declarations, Types);

    internal static readonly Lazy<ModelMcpRun.Built> Shared = new(() =>
        ModelMcpRun.Compile(Source(), loaded: true));
}
