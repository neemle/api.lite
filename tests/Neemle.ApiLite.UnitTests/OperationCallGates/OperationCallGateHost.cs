namespace Neemle.ApiLite.Tests;

internal static class OperationCallGateHost
{
    internal const string Source = Declarations + Services + Gated + Masked;

    private const string Declarations = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "free.use")]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Access),
            Reach = nameof(Shop.Access.ReachTenant), Permission = nameof(Shop.Access.Permitted))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(Shop.Access), Reach = nameof(Shop.Access.ReachNote),
            Parent = "tenantId", ParentOf = nameof(Shop.Access.TenantOfNote))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(Shop.Access), Reach = nameof(Shop.Access.ReachOrg))]
        [assembly: ApiLiteModel("jobId", typeof(int), typeof(Shop.Access), Reach = nameof(Shop.Access.ReachJob))]
        [assembly: ApiLiteModel("runId", typeof(long), typeof(Shop.Access), Reach = nameof(Shop.Access.ReachRun))]
        [assembly: ApiLiteGate(typeof(Shop.OwnerAttribute), Model = "tenantId", Method = nameof(Shop.Access.Owner))]
        [assembly: ApiLiteFacts(typeof(Shop.Facts))]
        [assembly: ApiLiteDenialAudit(typeof(Shop.Trail), nameof(Shop.Trail.Record))]

        """;

    private const string Services = """
        namespace Shop
        {
            public sealed class OwnerAttribute : Attribute { }

            public sealed class Access(OperationScript script, GateVerdicts verdicts)
            {
                public Task<bool> ReachTenant(Guid caller, Guid id) => Ask("reach " + caller + " " + id, "reach");
                public Task<bool> ReachNote(Guid caller, Guid id) => Ask("reach note " + id, "reach");
                public Task<bool> ReachOrg(Guid caller, string id) => Ask("reach org " + id, "reach");
                public Task<bool> ReachJob(Guid caller, int id) => Ask("reach job " + id, "reach");
                public Task<bool> ReachRun(Guid caller, long id) => Ask("reach run " + id, "reach");
                public Task<bool> Owner(Guid caller, Guid id) => Ask("owner " + id, "owner");

                public Task<bool> Permitted(Guid caller, Guid id, string permission) =>
                    Ask("permission " + permission + " " + caller + " " + id, "permission");

                public Task<Guid?> TenantOfNote(Guid id)
                {
                    script.Log.Add("parent " + id);
                    return Task.FromResult<Guid?>(verdicts.Grants("parent") ? GateVerdicts.Tenant : null);
                }

                private Task<bool> Ask(string asked, string question)
                {
                    script.Log.Add(asked);
                    return Task.FromResult(verdicts.Grants(question));
                }
            }

            public sealed class Authorizer(OperationScript script, GateVerdicts verdicts) : IAuthorizer
            {
                public Task<bool> HasPermissionAsync(string userId, string permission)
                {
                    script.Log.Add("authorizer " + userId + " " + permission);
                    return Task.FromResult(verdicts.Grants("authorizer"));
                }
            }

            public sealed class Stage(OperationScript script, GateVerdicts verdicts) : IAdmissionStage
            {
                public ValueTask<bool> AdmitAsync(HttpContext ctx)
                {
                    var facts = Facts.Of(ctx);
                    script.Log.Add("stage " + facts.TenantId + " " + facts.NoteId + " " + facts.OrgId + " "
                        + facts.JobId + " " + facts.RunId);
                    if (verdicts.Grants("stage")) return ValueTask.FromResult(true);
                    if (verdicts.StageStatus != 0) ctx.Response.StatusCode = verdicts.StageStatus;
                    return ValueTask.FromResult(false);
                }
            }

            public sealed class Trail(OperationScript script)
            {
                public Task Record(
                    Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId, Guid noteId)
                {
                    script.Log.Add("audit " + actor + " " + entityType + " " + entityId + " " + attempted + " "
                        + tenantId + " " + noteId);
                    return Task.CompletedTask;
                }
            }

            public sealed class Facts
            {
                private static readonly object Key = new();

                public Guid? TenantId { get; set; }
                public Guid? NoteId { get; set; }
                public string? OrgId { get; set; }
                public int? JobId { get; set; }
                public long? RunId { get; set; }

                public static Facts Of(HttpContext ctx)
                {
                    if (ctx.Items.TryGetValue(Key, out var stored) && stored is Facts facts) return facts;
                    var fresh = new Facts();
                    ctx.Items[Key] = fresh;
                    return fresh;
                }
            }
        }

        """;

    private const string Gated = """
        namespace Shop
        {
            [Authorize]
            [ApiController("gated")]
            public sealed class GatedController
            {
                public GatedController(OperationScript script) => script.Log.Add("controller");

                private static Task<Outcome<int>> Ran() => OperationScript.Current.Answer(1);

                [Grpc] [Get("t/{tenantId}")] public Task<Outcome<int>> Reached() => Ran();

                [Grpc] [Owner] [Get("t/{tenantId}/owned")] public Task<Outcome<int>> Owned() => Ran();

                [Grpc] [RequirePermission("notes.write")] [AuditPermissionDenial("note", "write")] [Get("n/{noteId}")]
                public Task<Outcome<int>> Written() => Ran();

                [Grpc] [RequirePermission("notes.read")] [Get("t/{tenantId}/read")]
                public Task<Outcome<int>> Read() => Ran();

                [Grpc] [Get("o/{orgId}")] public Task<Outcome<int>> Org() => Ran();

                [Grpc] [Get("j/{jobId}")] public Task<Outcome<int>> Job() => Ran();

                [Grpc] [Get("r/{runId}")] public Task<Outcome<int>> Run() => Ran();

                [Grpc] [RequirePermission("free.use")] [Get("free")] public Task<Outcome<int>> Free() => Ran();

                [Grpc] [Get("plain")] public Task<Outcome<int>> Plain() => Ran();
            }

            [ApiController("skipping", SkipResourceGates = true)]
            public sealed class SkippingController
            {
                [Grpc] [RequirePermission("free.use")] [Get("t/{tenantId}")]
                public Task<Outcome<int>> Skipped() => OperationScript.Current.Answer(1);
            }

            [ApiController("open")]
            public sealed class OpenController
            {
                [Grpc] [Get("any")] public Task<Outcome<int>> Any() => OperationScript.Current.Answer(1);
            }
        }

        """;

    private const string Masked = """
        namespace Shop
        {
            [Authorize]
            [ApiController("masked")]
            public sealed class MaskedController
            {
                private static Task<Outcome<int>> Ran() => OperationScript.Current.Answer(1);

                [McpTool("m.note", Description = "note", Mask = "No such note", EntryMask = "No such entry")]
                [Grpc] [RequirePermission("notes.write")] [Get("n/{noteId}")]
                [AuditPermissionDenial("note", "write", EntityIdRouteParameter = "noteId")]
                public Task<Outcome<int>> Note() => Ran();
            }
        }
        """;
}
