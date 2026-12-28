namespace Neemle.ApiLite.Tests;

// The one fixture host of the APIL-216 golden files (AC 1). It is compiled and generated, never called, so an action
// that throws is a whole action. A change to this text changes the golden files.
internal static class McpGoldenSource
{
    internal const string Host = "Golden.GoldenHost";

    internal const string Text = Declarations + Types + ArgumentTools + BodyTools + AccessTools + HostClass;

    private const string Declarations = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Validation;
        using Neemle.JsonLite;

        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Golden.RootAccess),
            Reach = nameof(Golden.RootAccess.CanAccessTenant), Permission = nameof(Golden.RootAccess.TenantPermission),
            Resolve = nameof(Golden.RootAccess.ResolveTenant))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(Golden.Access),
            Reach = nameof(Golden.Access.CanAccessScope), Parent = "tenantId",
            ParentOf = nameof(Golden.Access.TenantOfScope))]
        [assembly: ApiLiteModel("orgId", typeof(string), typeof(Golden.Access),
            Reach = nameof(Golden.Access.OrgReach))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(Golden.Access),
            Reach = nameof(Golden.Access.ProjectReach), Parent = "orgId",
            ParentOf = nameof(Golden.Access.OrgOfProject))]
        [assembly: ApiLiteGate(typeof(Golden.OwnerAttribute), Model = "tenantId",
            Method = nameof(Golden.RootAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(Golden.KeyedAttribute), Model = "tenantId",
            Method = nameof(Golden.RootAccess.TenantKeyed))]
        [assembly: ApiLiteFacts(typeof(Golden.Facts))]
        [assembly: ApiLiteDenialAudit(typeof(Golden.DenialLog), nameof(Golden.DenialLog.Record))]
        [assembly: ApiLiteWriteAudit(typeof(Golden.WriteLog), nameof(Golden.WriteLog.Record))]

        namespace Neemle.ApiLite
        {
            public static class ResolvableKinds
            {
                public const string Parcel = "parcel";
            }
        }

        """;

    private const string Types = """
        namespace Golden
        {
            public sealed class OwnerAttribute : Attribute { }

            public sealed class KeyedAttribute(string key) : Attribute { public string Key { get; } = key; }

            public sealed class Facts
            {
                public Guid? TenantId { get; set; }
                public Guid? ScopeId { get; set; }
                public string? OrgId { get; set; }
                public int? ProjectId { get; set; }

                public static Facts Of(HttpContext context) => new();
            }

            public sealed class RootAccess
            {
                public Task<bool> CanAccessTenant(Guid caller, Guid id) => throw new NotImplementedException();
                public Task<bool> TenantPermission(Guid caller, Guid id, string permission) =>
                    throw new NotImplementedException();
                public Task<Guid?> ResolveTenant(string kind, string idValue) => throw new NotImplementedException();
                public Task<bool> TenantOwner(Guid caller, Guid id) => throw new NotImplementedException();
                public Task<bool> TenantKeyed(Guid caller, Guid id, string key) =>
                    throw new NotImplementedException();
            }

            public sealed class Access
            {
                public Task<bool> CanAccessScope(Guid caller, Guid id) => throw new NotImplementedException();
                public Task<Guid?> TenantOfScope(Guid id) => throw new NotImplementedException();
                public Task<bool> OrgReach(Guid caller, string id) => throw new NotImplementedException();
                public Task<bool> ProjectReach(Guid caller, int id) => throw new NotImplementedException();
                public Task<string?> OrgOfProject(int id) => throw new NotImplementedException();
            }

            public sealed class DenialLog
            {
                public Task Record(
                    Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId, Guid scopeId,
                    string orgId, int projectId) => throw new NotImplementedException();
            }

            public sealed class WriteLog
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string action, Guid tenantId) =>
                    throw new NotImplementedException();
            }

            public sealed class SessionPat { }

            public interface IClock { }

            public sealed record Thing(Guid Id, string Name, Guid TenantId);

            public sealed record Wrapped(Thing Item);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
                public static string Render(Wrapped wrapped) => wrapped.Item.Name;
                public static string Shape(Thing thing) => "{}";
            }

            public sealed record Line([property: McpSchemaProse("what the line is")] string Label, double Amount);

            [McpEnvelope]
            public sealed record Report(
                Guid Id, [property: McpSchemaProse("how many")] int Count, string? Note, IReadOnlyList<Line> Lines);

            public static class ReportView
            {
                public static string Render(Report report) => "report";
            }

            public sealed record Mark(string Text, double? Weight, bool Done, Guid Ref);

            public sealed record Step(
                [property: Required] string? Label, int Order, JsonLiteValue? Value, IReadOnlyList<Mark>? Marks,
                [property: System.Text.Json.Serialization.JsonRequired] string? Source);

            public sealed record Plan(string Title, IReadOnlyList<Mark> Marks);

            public sealed record DraftBody(
                [property: Required, MaxLength(10)] string Title,
                [property: Email] string? Mail,
                [property: ApiParam("how many copies")] int Copies,
                [property: Required] string? Reason,
                [property: Required] IReadOnlyList<string> Tags,
                IReadOnlyList<string>? Labels,
                IReadOnlyList<Guid>? Watchers,
                Clearable<Guid> Owner,
                DateTime? Due,
                IReadOnlyList<Step>? Steps,
                [property: System.Text.Json.Serialization.JsonRequired] string? Origin,
                [property: McpConfiguredMap] ConfiguredFieldMap? Fields);

            public sealed record ExtraBody(
                string Name,
                [property: McpConfiguredMap(AllowsStringArrayValues = true, AllowsObjectValues = true)]
                IReadOnlyDictionary<string, object?>? Extra);

        """;

    private const string ArgumentTools = """
            [ApiController]
            public sealed class ArgumentTools(IClock clock)
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.required", Description = "every required scalar", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> Required(
                    Guid requiredId, [ApiParam("the name")] string requiredName, int requiredCount,
                    double requiredRatio, bool requiredFlag, JsonLiteValue requiredPayload) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.optional", Description = "every optional scalar", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> Optional(
                    Guid? id, string? name, int? count, double? ratio, bool? flag, DateTime? since,
                    JsonLiteValue? payload, [CurrentUser] Guid userId, CancellationToken cancellation) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.threestate", Description = "clearable and strict numbers", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> ThreeState(
                    Clearable<Guid> owner, Clearable<int> priority, [ApiParam("the quota")] StrictNumeric<int> quota,
                    StrictNumeric<double> weight) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.sets", Description = "sets of strings and Guids", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> Sets(
                    IReadOnlyList<string> tags, IReadOnlyList<string>? labels, List<string>? names,
                    IReadOnlyList<string?>? holes, IReadOnlyList<Guid> ids, List<Guid>? others) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.shapes", Description = "sets of shapes", Mask = "Refused", View = typeof(ThingView))]
                public Task<Outcome<Thing>> Shapes(
                    IReadOnlyList<Step> steps, IReadOnlyList<Plan>? plans, IReadOnlyList<Mark?>? sparse) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("args.pat", Description = "the token roles", Mask = "Refused", View = typeof(ThingView))]
                public Task<Outcome<Thing>> Pats(
                    [CurrentPat] McpCaller caller, [CurrentPat] SessionPat pat, [CurrentPat] SessionPat? spare) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("alias.read", Description = "read by either spelling", Mask = "Thing not found",
                    View = typeof(ThingView),
                    Arguments = new[] { "key = id | ref | uuid", "title = name | title" },
                    AliasHints = new[] { "ref = the older spelling of the id", "title = the older spelling of the name" },
                    Required = new[] { "note" }, RequiredGroups = new[] { "name | title" },
                    Malformed = new[]
                    {
                        "key = That id is not a UUID", "maybe = That maybe is not a UUID",
                        "others = Those ids are not UUIDs",
                    })]
                public Task<Outcome<Thing>> Aliases(
                    Guid key, [ApiParam("the name")] string? title, string? note, Guid? maybe,
                    IReadOnlyList<Guid>? others) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("mask.echo", Description = "a mask that echoes", Mask = "No thing '{name|code}' by {code}",
                    View = typeof(ThingView),
                    Malformed = new[]
                    {
                        "id = That id is not a UUID", "count = The count is not a whole number",
                        "ratio = The ratio is not a number", "until = That date is not readable",
                    })]
                public Task<Outcome<Thing>> Echo(
                    Guid id, int count, double ratio, string? name, string? code, DateTime? until) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("mask.entry", Description = "entry mask and published refusals", Mask = "Thing not found",
                    View = typeof(ThingView), EntryMask = "Entry not found",
                    PublishedRefusals = new[] { "Locked by another editor", "Archived" })]
                public Task<Outcome<Thing>> EntryAndPublished(Guid id) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("mask.entryonly", Description = "entry mask alone", Mask = "Thing not found",
                    View = typeof(ThingView), EntryMask = "Entry not found")]
                public Task<Outcome<Thing>> EntryOnly(Guid id) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "argument matrix")]
                [McpTool("mask.published", Description = "a published refusal alone", Mask = "Thing not found",
                    View = typeof(ThingView), PublishedRefusals = new[] { "Archived" })]
                public Task<Outcome<Thing>> Published(Guid id) => throw new NotImplementedException();
            }

        """;

    private const string BodyTools = """
            [ApiController]
            public sealed class BodyTools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "bodies")]
                [McpTool("body.put", Description = "put a draft", Mask = "Refused", View = typeof(ThingView),
                    Arguments = new[]
                    {
                        "draft.Title = title | heading", "draft.Tags = keywords", "draft.Reason = because",
                    },
                    AliasHints = new[] { "heading = the older spelling of the title" },
                    RequiredGroups = new[] { "title | heading" })]
                public Task<Outcome<Thing>> Put([ApiParam("which")] string key, DraftBody draft) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "bodies")]
                [McpTool("body.extra", Description = "a wide configured map", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> Extra(ExtraBody body) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "shapes of an answer")]
                [McpTool("report.read", Description = "an envelope answer", Mask = "Refused",
                    View = typeof(ReportView))]
                public Task<Outcome<Report>> ReadReport(Guid id) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "shapes of an answer")]
                [McpTool("thing.structured", Description = "a hand-written structured answer", Mask = "Refused",
                    View = typeof(ThingView), Structured = "Shape")]
                public Task<Outcome<Thing>> Structured(Guid id) => throw new NotImplementedException();
            }

            [ApiController]
            public sealed class CheckedTools
            {
                [Get("find")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "parameter checks")]
                [McpTool("check.find", Description = "an endpoint that is a tool", Mask = "Refused",
                    View = typeof(ThingView))]
                public Task<Outcome<Thing>> Find(
                    [ApiParam("how many", Minimum = 1, Maximum = 50)] int? limit,
                    [ApiParam("the text", MinLength = 2, MaxLength = 20)] string? q,
                    [ApiParam("the order", Values = new[] { "asc", "desc" })] string? order,
                    [ApiParam("the kinds", Single = true, MinLength = 1)] IReadOnlyList<string>? kinds) =>
                    throw new NotImplementedException();
            }

        """;

    private const string AccessTools = """
            [Authorize]
            public sealed class AccessTools(IClock clock, RootAccess access)
            {
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("bound.tenant", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundTenant(Guid tenantId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("bound.scope", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundScope(Guid scopeId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "a")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "b")]
                [McpTool("bound.two", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundTwo(Guid a, Guid b) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId", AbsentReason = "all")]
                [McpTool("bound.optional", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundOptional(Guid? tenantId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
                [McpTool("bound.project", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundProject(int projectId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
                [McpTool("bound.org", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> BoundOrg(string orgId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
                [McpTool("resolved.tenant", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> ResolvedTenant(Guid id) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Unscoped, Reason = "user level")]
                [McpTool("unscoped.user", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> UnscopedUser([CurrentUser] Guid userId) =>
                    throw new NotImplementedException();

                [Owner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("gate.owner", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> GateOwner(Guid tenantId) => throw new NotImplementedException();

                [Keyed("publish")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("gate.keyed", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> GateKeyed(Guid tenantId) => throw new NotImplementedException();

                [Owner]
                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("permission.gated", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionGated(Guid tenantId) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("permission.tenant", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionTenant(Guid tenantId) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("permission.scope", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionScope(Guid scopeId) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "projectId", Arg = "projectId")]
                [McpTool("permission.project", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionProject(int projectId) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Unscoped, Reason = "user level")]
                [McpTool("permission.none", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionNone() => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Resolved, Model = "tenantId", Kind = ResolvableKinds.Parcel, IdArg = "id")]
                [McpTool("permission.resolved", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionResolved(Guid id) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "a", AbsentReason = "all")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "b", AbsentReason = "all")]
                [McpTool("permission.optional", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> PermissionOptional(Guid? a, Guid? b) =>
                    throw new NotImplementedException();

                [RequirePermission("items.write")]
                [AuditPermissionDenial("item", "write", EntityIdRouteParameter = "itemId")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("audit.permission", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> AuditedPermission(Guid scopeId, Guid itemId) =>
                    throw new NotImplementedException();

                [RequirePermission("items.delete")]
                [AuditPermissionDenial("item", "delete")]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("audit.permissionbare", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> AuditedPermissionBare(Guid tenantId) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("audit.refusal", Description = "d", Mask = "Masked", View = typeof(ThingView),
                    AuditDenial = "note read", DenialArg = "noteId", DenialFacts = new[] { "reason = reason" })]
                public Task<Outcome<Thing>> AuditedRefusal(Guid tenantId, Guid noteId, string? reason) =>
                    throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("write.create", Description = "d", Mask = "Masked", View = typeof(ThingView),
                    StampFrom = ".", Audit = "item created")]
                public Task<Outcome<Thing>> WriteCreate(Guid tenantId) => throw new NotImplementedException();

                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("write.nested", Description = "d", Mask = "Masked", View = typeof(ThingView),
                    StampFrom = "Item", Audit = "item moved")]
                public Task<Outcome<Wrapped>> WriteNested(Guid tenantId) => throw new NotImplementedException();
            }

            [ApiController(SkipResourceGates = true)]
            [Authorize]
            public sealed class SkippedGateTools
            {
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("skip.scope", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> SkippedScope(Guid scopeId) => throw new NotImplementedException();

                [Owner]
                [McpAccess(McpAccessClass.Bound, Model = "tenantId", Arg = "tenantId")]
                [McpTool("skip.gated", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> SkippedGated(Guid tenantId) => throw new NotImplementedException();

                [RequirePermission("items.write")]
                [McpAccess(McpAccessClass.Bound, Model = "scopeId", Arg = "scopeId")]
                [McpTool("skip.permission", Description = "d", Mask = "Masked", View = typeof(ThingView))]
                public Task<Outcome<Thing>> SkippedPermission(Guid scopeId) => throw new NotImplementedException();
            }

            public sealed class OpenTools
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "public write")]
                [McpTool("write.open", Description = "d", Mask = "Masked", View = typeof(ThingView),
                    StampFrom = ".", Audit = "item opened")]
                public Task<Outcome<Thing>> WriteOpen(string name) => throw new NotImplementedException();
            }

        """;

    private const string HostClass = """
            [McpToolHost]
            public partial class GoldenHost : McpHost
            {
                [McpDenialRows("note")]
                private Task AuditDenial(
                    McpCaller caller, Guid userId, Guid id, string entityType, string operation,
                    (string Key, string? Value)[] facts) => Task.CompletedTask;
            }
        }
        """;
}
