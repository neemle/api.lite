namespace Neemle.ApiLite.Tests;

internal static class ModelMcpHosts
{
    internal const string Models = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(MmAccess), Reach = nameof(MmAccess.CanAccessTenant),
            Resolve = nameof(MmAccess.TenantResolve))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(MmAccess), Reach = nameof(MmAccess.CanAccessScope),
            Parent = "tenantId", ParentOf = nameof(MmAccess.ScopeTenantId))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(MmAccess), Reach = nameof(MmAccess.OrgReach),
            Resolve = nameof(MmAccess.OrgResolve))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(MmAccess), Reach = nameof(MmAccess.ProjectReach),
            Parent = "orgId", ParentOf = nameof(MmAccess.OrgOfProject))]
        [assembly: ApiLiteModel("jobId", typeof(long), typeof(MmAccess), Reach = nameof(MmAccess.JobReach),
            Parent = "projectId", ParentOf = nameof(MmAccess.ProjectOfJob))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(MmAccess))]
        [assembly: ApiLiteGate(typeof(MmOwnerAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(MmKeyedAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(MmEditAttribute), Model = "projectId", Method = nameof(MmAccess.ProjectEdit))]
        [assembly: ApiLiteDenialAudit(typeof(MmAudit), nameof(MmAudit.RecordAsync))]

        """;

    internal const string Types = """
        public sealed class MmOwnerAttribute : Attribute { }

        public sealed class MmEditAttribute : Attribute { }

        public sealed class MmKeyedAttribute(string key) : Attribute { public string Key { get; } = key; }

        public sealed class MmAccess
        {
            public static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

            public List<string> Calls { get; } = [];
            public HashSet<string> Denied { get; } = [];
            public Guid? TenantOf { get; set; } = Tenant;
            public string? OrgOf { get; set; } = "acme";
            public int? ProjectOf { get; set; } = 7;
            public Guid? TenantResolved { get; set; } = Tenant;
            public string? OrgResolved { get; set; } = "acme";

            public Task<bool> CanAccessTenant(Guid caller, Guid id) => Ask("CanAccessTenant:" + id);
            public Task<bool> CanAccessScope(Guid caller, Guid id) => Ask("CanAccessScope:" + id);
            public Task<bool> TenantOwner(Guid caller, Guid id) => Ask("TenantOwner:" + id);
            public Task<bool> TenantKeyed(Guid caller, Guid id, string key) => Ask("TenantKeyed:" + key + ":" + id);
            public Task<bool> OrgReach(Guid caller, string id) => Ask("OrgReach:" + id);
            public Task<bool> ProjectReach(Guid caller, int id) => Ask("ProjectReach:" + id);
            public Task<bool> ProjectEdit(Guid caller, int id) => Ask("ProjectEdit:" + id);
            public Task<bool> JobReach(Guid caller, long id) => Ask("JobReach:" + id);

            public Task<Guid?> ScopeTenantId(Guid id)
            {
                Calls.Add("ScopeTenantId:" + id);
                return Task.FromResult(TenantOf);
            }

            public Task<string?> OrgOfProject(int id)
            {
                Calls.Add("OrgOfProject:" + id);
                return Task.FromResult(OrgOf);
            }

            public Task<int?> ProjectOfJob(long id)
            {
                Calls.Add("ProjectOfJob:" + id);
                return Task.FromResult(ProjectOf);
            }

            public Task<Guid?> TenantResolve(string kind, string idValue)
            {
                Calls.Add("TenantResolve:" + kind + ":" + idValue);
                return Task.FromResult(TenantResolved);
            }

            public Task<string?> OrgResolve(string kind, string idValue)
            {
                Calls.Add("OrgResolve:" + kind + ":" + idValue);
                return Task.FromResult(OrgResolved);
            }

            private Task<bool> Ask(string call)
            {
                Calls.Add(call);
                return Task.FromResult(!Denied.Contains(call));
            }
        }

        public sealed class MmAudit
        {
            public Task RecordAsync(
                Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId, Guid scopeId,
                string orgId, int projectId, long jobId, Guid noteId) => Task.CompletedTask;
        }

        public sealed class MmAuthorizer : IAuthorizer
        {
            public static readonly List<string> Asked = [];

            public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId)
            {
                Asked.Add(permission + "|" + tenantId);
                return Task.FromResult(!permission.StartsWith("deny", StringComparison.Ordinal));
            }
        }

        """;

    internal static string Source(string tools, string host = ModelMcpRun.Host) =>
        ModelMcpRun.Source(tools, Models, Types).Replace(ModelMcpRun.Host, host, StringComparison.Ordinal);
}
