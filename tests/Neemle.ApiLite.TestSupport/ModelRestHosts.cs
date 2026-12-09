namespace Neemle.ApiLite.Tests;

internal static class ModelRestHosts
{
    internal const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        """;

    internal const string LeaseVibeModels = """
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessTenant),
            Permission = nameof(LvAccess.TenantPermission))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(LvAccess), Reach = nameof(LvAccess.CanAccessScope),
            Parent = "tenantId", ParentOf = nameof(LvAccess.ScopeTenantId))]

        """;

    internal const string LeaseVibeGates = """
        [assembly: ApiLiteGate(typeof(LvOwnerAttribute), Model = "tenantId", Method = nameof(LvAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(LvMemberAttribute), Model = "tenantId", Method = nameof(LvAccess.IsTenantMember))]
        [assembly: ApiLiteGate(typeof(LvKeyedAttribute), Model = "tenantId", Method = nameof(LvAccess.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(LvMutateAttribute), Model = "scopeId", Method = nameof(LvAccess.CanMutateScope))]

        """;

    internal const string LeaseVibeFacts = """
        [assembly: ApiLiteFacts(typeof(LvFacts))]

        """;

    internal const string LeaseVibeAudit = """
        [assembly: ApiLiteDenialAudit(typeof(LvAudit), nameof(LvAudit.Record))]

        """;

    internal const string LeaseVibe = LeaseVibeModels + LeaseVibeGates + LeaseVibeFacts + LeaseVibeAudit;

    internal const string LeaseVibeTypes = """
        public sealed class LvOwnerAttribute : Attribute { }

        public sealed class LvMemberAttribute : Attribute { }

        public sealed class LvMutateAttribute : Attribute { }

        public sealed class LvKeyedAttribute(string key) : Attribute { public string Key { get; } = key; }

        public sealed class LvAccess
        {
            public List<string> Calls { get; } = [];
            public bool Granted { get; set; } = true;
            public bool Permitted { get; set; } = true;
            public Guid? Owning { get; set; }

            public Task<bool> CanAccessTenant(Guid caller, Guid id) => Ask("CanAccessTenant", id, Granted);
            public Task<bool> CanAccessScope(Guid caller, Guid id) => Ask("CanAccessScope", id, Granted);
            public Task<bool> CanMutateScope(Guid caller, Guid id) => Ask("CanMutateScope", id, Granted);
            public Task<bool> TenantOwner(Guid caller, Guid id) => Ask("TenantOwner", id, Granted);
            public Task<bool> IsTenantMember(Guid caller, Guid id) => Ask("IsTenantMember", id, Granted);
            public Task<bool> TenantKeyed(Guid caller, Guid id, string key) => Ask("TenantKeyed:" + key, id, Granted);
            public Task<bool> TenantPermission(Guid caller, Guid id, string permission) =>
                Ask("TenantPermission:" + permission, id, Permitted);

            public Task<Guid?> ScopeTenantId(Guid id)
            {
                Calls.Add("ScopeTenantId:" + id);
                return Task.FromResult(Owning);
            }

            private Task<bool> Ask(string name, Guid id, bool answer)
            {
                Calls.Add(name + ":" + id);
                return Task.FromResult(answer);
            }
        }

        public sealed class LvFacts
        {
            private static readonly object Key = new();

            public Guid? TenantId { get; set; }
            public Guid? ScopeId { get; set; }

            public static LvFacts Of(HttpContext ctx)
            {
                if (ctx.Items.TryGetValue(Key, out var stored) && stored is LvFacts facts) return facts;
                var created = new LvFacts();
                ctx.Items[Key] = created;
                return created;
            }
        }

        public sealed class ScopeOnlyAudit
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid scopeId) =>
                Task.CompletedTask;
        }

        public sealed class TextAudit
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, string orgId) =>
                Task.CompletedTask;
        }

        public sealed class LvAudit
        {
            public List<string> Rows { get; } = [];

            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId)
            {
                Rows.Add($"{actor}|{entityType}|{entityId}|{attempted}|{tenantId}");
                return Task.CompletedTask;
            }
        }

        """;

    internal const string SecondModels = """
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(OrgAccess), Reach = nameof(OrgAccess.OrgReach),
            Permission = nameof(OrgAccess.OrgPermission))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(OrgAccess), Reach = nameof(OrgAccess.ProjectReach),
            Parent = "orgId", ParentOf = nameof(OrgAccess.OrgOfProject))]
        [assembly: ApiLiteModel("jobId", typeof(long), typeof(OrgAccess), Reach = nameof(OrgAccess.JobReach),
            Parent = "projectId", ParentOf = nameof(OrgAccess.ProjectOfJob))]
        [assembly: ApiLiteGate(typeof(ProjectEditAttribute), Model = "projectId", Method = nameof(OrgAccess.ProjectEdit))]
        [assembly: ApiLiteFacts(typeof(OrgFacts))]
        [assembly: ApiLiteDenialAudit(typeof(OrgAudit), nameof(OrgAudit.Record))]

        """;

    internal const string SecondTypes = """
        public sealed class ProjectEditAttribute : Attribute { }

        public sealed class OrgAccess
        {
            public List<string> Calls { get; } = [];
            public bool Granted { get; set; } = true;
            public bool Permitted { get; set; } = true;
            public string? OrgOf { get; set; } = "acme";
            public int? ProjectOf { get; set; } = 7;

            public Task<bool> OrgReach(Guid caller, string id) => Ask("OrgReach:" + id, Granted);
            public Task<bool> ProjectReach(Guid caller, int id) => Ask("ProjectReach:" + id, Granted);
            public Task<bool> JobReach(Guid caller, long id) => Ask("JobReach:" + id, Granted);
            public Task<bool> ProjectEdit(Guid caller, int id) => Ask("ProjectEdit:" + id, Granted);
            public Task<bool> OrgPermission(Guid caller, string id, string permission) =>
                Ask("OrgPermission:" + id + ":" + permission, Permitted);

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

            private Task<bool> Ask(string name, bool answer)
            {
                Calls.Add(name);
                return Task.FromResult(answer);
            }
        }

        public sealed class OrgFacts
        {
            private static readonly object Key = new();

            public string? OrgId { get; set; }
            public int? ProjectId { get; set; }
            public long? JobId { get; set; }

            public static OrgFacts Of(HttpContext ctx)
            {
                if (ctx.Items.TryGetValue(Key, out var stored) && stored is OrgFacts facts) return facts;
                var created = new OrgFacts();
                ctx.Items[Key] = created;
                return created;
            }
        }

        public sealed class OrgAudit
        {
            public List<string> Rows { get; } = [];

            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, string orgId, int projectId)
            {
                Rows.Add($"{actor}|{entityType}|{entityId}|{attempted}|{orgId}|{projectId}");
                return Task.CompletedTask;
            }
        }

        """;
}
