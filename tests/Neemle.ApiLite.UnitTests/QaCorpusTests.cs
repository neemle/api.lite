using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-219): MCP gate, permission and audit shapes the goldens do not hold. Nothing is asserted about the
// output: it is recorded, and the workflow compares the records of the base generator with those of the head one.
public sealed class QaCorpusTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("orgKey", typeof(string), typeof(Qa.Access), Reach = nameof(Qa.Access.OrgReach),
            Permission = nameof(Qa.Access.OrgPermission), Resolve = nameof(Qa.Access.ResolveOrg))]
        [assembly: ApiLiteModel("teamId", typeof(int), typeof(Qa.Access), Reach = nameof(Qa.Access.TeamReach),
            Parent = "orgKey", ParentOf = nameof(Qa.Access.OrgOfTeam), Resolve = nameof(Qa.Access.ResolveTeam))]
        [assembly: ApiLiteModel("projectId", typeof(long), typeof(Qa.Projects), Reach = nameof(Qa.Projects.ProjectReach),
            Parent = "teamId", ParentOf = nameof(Qa.Projects.TeamOfProject), Resolve = nameof(Qa.Projects.ResolveProject))]
        [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.JobReach),
            Parent = "projectId", ParentOf = nameof(Qa.Access.ProjectOfJob), Resolve = nameof(Qa.Access.ResolveJob))]
        [assembly: ApiLiteModel("itemId", typeof(Guid), typeof(Qa.Items), Parent = "projectId",
            ParentOf = nameof(Qa.Items.ProjectOfItem))]
        [assembly: ApiLiteModel("tagId", typeof(string), typeof(Qa.Access))]
        [assembly: ApiLiteModel("plainId", typeof(Guid), typeof(Qa.Access))]
        [assembly: ApiLiteModel("seqId", typeof(int), typeof(Qa.Access), Permission = nameof(Qa.Access.SeqPermission))]
        [assembly: ApiLiteModel("deskId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.DeskReach),
            Resolve = nameof(Qa.Access.ResolveDesk))]
        [assembly: ApiLiteModel("seatId", typeof(Guid), typeof(Qa.Access), Parent = "deskId",
            ParentOf = nameof(Qa.Access.DeskOfSeat))]
        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.TenantReach),
            Permission = nameof(Qa.Access.TenantPermission), Resolve = nameof(Qa.Access.ResolveTenant))]
        [assembly: ApiLiteModel("areaId", typeof(int), typeof(Qa.Access), Reach = nameof(Qa.Access.AreaReach),
            Parent = "tenantId", ParentOf = nameof(Qa.Access.TenantOfArea))]
        [assembly: ApiLiteModel("unitId", typeof(string), typeof(Qa.Access), Parent = "areaId",
            ParentOf = nameof(Qa.Access.AreaOfUnit))]
        [assembly: ApiLiteModel("cellId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.CellReach),
            Parent = "unitId", ParentOf = nameof(Qa.Access.UnitOfCell), Resolve = nameof(Qa.Access.ResolveCell))]
        [assembly: ApiLiteGate(typeof(Qa.NamedAttribute), Model = "projectId", Method = nameof(Qa.Projects.Named))]
        [assembly: ApiLiteGate(typeof(Qa.TeamGateAttribute), Model = "teamId", Method = nameof(Qa.Access.TeamEdit))]
        [assembly: ApiLiteGate(typeof(Qa.TagGateAttribute), Model = "tagId", Method = nameof(Qa.Access.TagEdit))]
        [assembly: ApiLiteGate(typeof(Qa.CellGateAttribute), Model = "cellId", Method = nameof(Qa.Access.CellEdit))]
        /*FACTS*/
        /*AUDIT*/
        /*WRITE*/

        namespace Neemle.ApiLite
        {
            public static class ResolvableKinds
            {
                public const string Parcel = "parcel";
            }
        }

        namespace Qa
        {
            public sealed class NamedAttribute(string name) : Attribute { public string Name { get; } = name; }
            public sealed class TeamGateAttribute : Attribute { }
            public sealed class TagGateAttribute : Attribute { }
            public sealed class CellGateAttribute : Attribute { }

            public sealed class Access
            {
                public Task<bool> OrgReach(Guid c, string id) => Task.FromResult(true);
                public Task<bool> OrgPermission(Guid c, string id, string p) => Task.FromResult(true);
                public Task<string?> ResolveOrg(string kind, string idValue) => Task.FromResult<string?>(null);
                public Task<bool> TeamReach(Guid c, int id) => Task.FromResult(true);
                public Task<bool> TeamEdit(Guid c, int id) => Task.FromResult(true);
                public Task<string?> OrgOfTeam(int id) => Task.FromResult<string?>(null);
                public Task<int?> ResolveTeam(string kind, string idValue) => Task.FromResult<int?>(null);
                public Task<bool> JobReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<long?> ProjectOfJob(Guid id) => Task.FromResult<long?>(null);
                public Task<Guid?> ResolveJob(string kind, string idValue) => Task.FromResult<Guid?>(null);
                public Task<bool> TagEdit(Guid c, string id) => Task.FromResult(true);
                public Task<bool> SeqPermission(Guid c, int id, string p) => Task.FromResult(true);
                public Task<bool> DeskReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<Guid?> ResolveDesk(string kind, string idValue) => Task.FromResult<Guid?>(null);
                public Task<Guid?> DeskOfSeat(Guid id) => Task.FromResult<Guid?>(null);
                public Task<bool> TenantReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<bool> TenantPermission(Guid c, Guid id, string p) => Task.FromResult(true);
                public Task<Guid?> ResolveTenant(string kind, string idValue) => Task.FromResult<Guid?>(null);
                public Task<bool> AreaReach(Guid c, int id) => Task.FromResult(true);
                public Task<Guid?> TenantOfArea(int id) => Task.FromResult<Guid?>(null);
                public Task<int?> AreaOfUnit(string id) => Task.FromResult<int?>(null);
                public Task<bool> CellReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<bool> CellEdit(Guid c, Guid id) => Task.FromResult(true);
                public Task<string?> UnitOfCell(Guid id) => Task.FromResult<string?>(null);
                public Task<Guid?> ResolveCell(string kind, string idValue) => Task.FromResult<Guid?>(null);
            }

            public sealed class Projects
            {
                public Task<bool> ProjectReach(Guid c, long id) => Task.FromResult(true);
                public Task<bool> Named(Guid c, long id, string name) => Task.FromResult(true);
                public Task<int?> TeamOfProject(long id) => Task.FromResult<int?>(null);
                public Task<long?> ResolveProject(string kind, string idValue) => Task.FromResult<long?>(null);
            }

            public sealed class Items
            {
                public Task<long?> ProjectOfItem(Guid id) => Task.FromResult<long?>(null);
            }

            public sealed class Facts
            {
                public string? OrgKey { get; set; }
                public int? TeamId { get; set; }
                public long? ProjectId { get; set; }
                public Guid? JobId { get; set; }
                public Guid? ItemId { get; set; }
                public string? TagId { get; set; }
                public Guid? PlainId { get; set; }
                public int? SeqId { get; set; }
                public Guid? DeskId { get; set; }
                public Guid? SeatId { get; set; }
                public Guid? TenantId { get; set; }
                public int? AreaId { get; set; }
                public string? UnitId { get; set; }
                public Guid? CellId { get; set; }
                public static Facts Of(HttpContext context) => new();
            }

            public sealed class Trail
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, string orgKey,
                    int teamId, long projectId, Guid jobId, Guid itemId, string tagId, Guid deskId, int seqId,
                    Guid tenantId, int areaId, string unitId, Guid cellId) => Task.CompletedTask;
            }

            public sealed class WriteLog
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string action, int teamId,
                    Guid tenantId, string orgKey) => Task.CompletedTask;
            }

            public sealed class SessionPat { }

            public sealed record Thing(Guid Id, string Name, int TeamId, Guid TenantId, string OrgKey);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            public static class Actor { public static IDisposable Enter(Guid id) => null!; }

            public sealed class UniqueViolation : Exception { }

            /*TOOLS*/

            [McpToolHost]
            public partial class QaHost : McpHost
            {
                [McpDenialRows("note")]
                private Task AuditDenial(
                    McpCaller caller, Guid userId, Guid id, string entityType, string operation,
                    (string Key, string? Value)[] facts) => Task.CompletedTask;
            }
        }
        """;

    private const string Facts = "[assembly: ApiLiteFacts(typeof(Qa.Facts))]";

    private const string Audit = "[assembly: ApiLiteDenialAudit(typeof(Qa.Trail), nameof(Qa.Trail.Record))]";

    private const string Write = "[assembly: ApiLiteWriteAudit(typeof(Qa.WriteLog), nameof(Qa.WriteLog.Record))]";

    private static readonly (string Token, string Type)[] Models =
    [
        ("orgKey", "string"), ("teamId", "int"), ("projectId", "long"), ("jobId", "Guid"), ("itemId", "Guid"),
        ("tagId", "string"), ("plainId", "Guid"), ("seqId", "int"), ("deskId", "Guid"), ("seatId", "Guid"),
        ("tenantId", "Guid"), ("areaId", "int"), ("unitId", "string"), ("cellId", "Guid"),
    ];

    private static readonly string[] Resolvable =
        ["orgKey", "teamId", "projectId", "jobId", "deskId", "tenantId", "cellId"];

    private static string Bound(string model, string arg, string extra = "") =>
        $"[McpAccess(McpAccessClass.Bound, Model = \"{model}\", Arg = \"{arg}\"{extra})]";

    private static string Resolved(string model, string arg) =>
        $"[McpAccess(McpAccessClass.Resolved, Model = \"{model}\", Kind = ResolvableKinds.Parcel, IdArg = \"{arg}\")]";

    private const string Unscoped = "[McpAccess(McpAccessClass.Unscoped, Reason = \"corpus\")]";

    private const string Absent = ", AbsentReason = \"all\"";

    private const string Permission = "[RequirePermission(\"p.write\")]";

    private static string Denial(string entityIdParameter = "") =>
        "[AuditPermissionDenial(\"row\", \"write\""
        + (entityIdParameter.Length > 0 ? $", EntityIdRouteParameter = \"{entityIdParameter}\"" : "") + ")]";

    // Each entry: the attributes of one tool and its parameter list.
    private static List<(string Attributes, string Parameters)> Authorized()
    {
        var tools = new List<(string, string)>();
        foreach (var (model, type) in Models)
        {
            var optional = type == "Guid" ? "Guid?" : type == "string" ? "string?" : type + "?";
            tools.Add((Bound(model, "a"), $"{type} a"));
            tools.Add((Permission + Bound(model, "a"), $"{type} a"));
            tools.Add((Permission + Denial() + Bound(model, "a"), $"{type} a"));
            tools.Add((Permission + Denial("row") + Bound(model, "a"), $"{type} a, Guid row"));
            tools.Add((Bound(model, "a") + Bound(model, "b"), $"{type} a, {type} b"));
            tools.Add((Permission + Bound(model, "a") + Bound(model, "b"), $"{type} a, {type} b"));
            tools.Add((Bound(model, "a", Absent), $"{optional} a"));
            tools.Add((Permission + Bound(model, "a", Absent), $"{optional} a"));
            tools.Add((Permission + Denial() + Bound(model, "a", Absent) + Bound(model, "b", Absent),
                $"{optional} a, {optional} b"));
            tools.Add((Bound(model, "a"), $"{optional} a"));
            if (!Resolvable.Contains(model)) continue;
            tools.Add((Resolved(model, "a"), "Guid a"));
            tools.Add((Permission + Resolved(model, "a"), "Guid a"));
            tools.Add((Permission + Denial() + Resolved(model, "a"), "Guid a"));
            tools.Add((Permission + Resolved(model, "a") + Bound(model, "b"), $"Guid a, {type} b"));
        }

        var mixed = new[]
        {
            (Bound("orgKey", "a") + Bound("jobId", "b"), "string a, Guid b"),
            (Bound("jobId", "a") + Bound("teamId", "b") + Bound("seatId", "c"), "Guid a, int b, Guid c"),
            (Bound("cellId", "a") + Bound("orgKey", "b") + Bound("deskId", "c"), "Guid a, string b, Guid c"),
            (Bound("cellId", "a") + Bound("areaId", "b"), "Guid a, int b"),
        };
        foreach (var (access, parameters) in mixed)
        {
            tools.Add((access, parameters));
            tools.Add((Permission + access, parameters));
            tools.Add((Permission + Denial() + access, parameters));
        }

        foreach (var (gate, model, type) in new[]
        {
            ("[Named(\"rename\")]", "projectId", "long"), ("[TeamGate]", "teamId", "int"),
            ("[TagGate]", "tagId", "string"), ("[CellGate]", "cellId", "Guid"),
        })
        {
            tools.Add((gate + Bound(model, "a"), $"{type} a"));
            tools.Add((gate + Permission + Denial() + Bound(model, "a"), $"{type} a"));
            tools.Add((gate + Bound(model, "a") + Bound("jobId", "b"), $"{type} a, Guid b"));
        }

        tools.Add((Unscoped, "Guid a"));
        tools.Add((Permission + Unscoped, ""));
        tools.Add((Permission + Denial() + Unscoped, ""));
        tools.Add((Bound("cellId", "a"), "Guid a, [CurrentPat] SessionPat pat"));
        tools.Add((Permission + Bound("tenantId", "a"), "Guid a, [CurrentPat] SessionPat pat, [CurrentUser] Guid u"));
        return tools;
    }

    private static string Tool(string name, string attributes, string parameters, string extra = "") =>
        attributes + $"[McpTool(\"{name}\", Description = \"d\", Mask = \"Masked\", View = typeof(ThingView){extra})]"
        + $"public Task<Outcome<Thing>> {name.Replace('.', '_')}({parameters}) => null!;\n";

    private static string Tools(bool audit, bool write)
    {
        var authorized = string.Concat(Authorized().Select((t, n) => Tool("t." + n, t.Attributes, t.Parameters)));
        var written = write
            ? Tool("w.create", Bound("teamId", "a"), "int a", ", StampFrom = \".\", Audit = \"row created\"")
                + Tool("w.cell", Permission + Bound("cellId", "a"), "Guid a",
                    ", StampFrom = \".\", Audit = \"row moved\"")
            : "";
        var hook = Tool("d.note", Bound("cellId", "a"), "Guid a, Guid noteId, string? reason",
            ", AuditDenial = \"note read\", DenialArg = \"noteId\", DenialFacts = new[] { \"reason = reason\" }");
        var skipped = string.Concat(new[]
        {
            (Bound("jobId", "a"), "Guid a"), (Permission + Bound("cellId", "a"), "Guid a"),
            (Permission + Denial() + Bound("seatId", "a"), "Guid a"),
            ("[CellGate]" + Bound("cellId", "a"), "Guid a"), (Resolved("cellId", "a"), "Guid a"),
            ("[TeamGate]" + Bound("teamId", "a") + Bound("jobId", "b"), "int a, Guid b"),
        }.Select((t, n) => Tool("s." + n, t.Item1, t.Item2)));
        var open = Tool("o.user", Unscoped, "[CurrentUser] Guid u")
            + (write ? Tool("o.write", Unscoped, "string a", ", StampFrom = \".\", Audit = \"row opened\"") : "")
            + Tool("o.cell", Bound("cellId", "a"), "Guid a");
        return "[Authorize] public sealed class Held\n{\n" + authorized + written + hook + "}\n"
            + "[ApiController(SkipResourceGates = true)] [Authorize] public sealed class Skipped\n{\n" + skipped
            + "}\n" + "public sealed class Open\n{\n" + open + "}\n";
    }

    [Theory]
    [InlineData(true, true, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, true)]
    public void Record(bool facts, bool audit, bool write, bool wrapped)
    {
        var source = Source.Replace("/*FACTS*/", facts ? Facts : "", StringComparison.Ordinal)
            .Replace("/*AUDIT*/", audit ? Audit : "", StringComparison.Ordinal)
            .Replace("/*WRITE*/", write ? Write : "", StringComparison.Ordinal)
            .Replace("/*TOOLS*/", Tools(audit, write), StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "McpCorpus", source, McpGoldenReferences.All(), uniqueName: false);
        var properties = wrapped
            ? new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteActorEnter"] = "global::Qa.Actor.Enter",
                ["build_property.ApiLiteUniqueViolationCatch"] = "catch (global::Qa.UniqueViolation)",
            })
            : BuildProperties.None;

        var run = GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new McpToolGenerator(), new RegistrationGenerator(),
            new ValidationGenerator(), new JsonCodecGenerator());

        QaDump.Write(compilation, run.Result, "corpus-");
        var text = string.Concat(run.Result.Results.SelectMany(r => r.GeneratedSources)
            .Select(s => s.SourceText.ToString()));
        int Count(string pattern) => System.Text.RegularExpressions.Regex.Matches(text, pattern).Count;
        var errors = run.Output.GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage()).Distinct().ToArray();
        Console.WriteLine($"QACORPUS facts={facts} audit={audit} write={write} wrapped={wrapped} "
            + $"chars={text.Length} access={Count(@"__acc\d+_\d+ =")} parents={Count(@"__p\d+_\d+ = await")} "
            + $"asked={Count(@"if \(!await __acc")} granted={Count(@"var __granted\d+ =")} "
            + $"authorizer={Count(@"HasPermissionAsync\(")} records={Count(@"\.Record\(")} "
            + $"stamps={Count(@"__facts\.\w+ = ")} resolves={Count(@"var __rs\d+ =")} "
            + $"refusalHook={Count("ApiLiteRefused")} diagnostics={run.Result.Diagnostics.Length} "
            + $"compileErrors={errors.Length} " + string.Join(" | ", errors.Take(3)));
        foreach (var kind in run.Result.Diagnostics.GroupBy(d => d.Id))
            Console.WriteLine($"QACORPUS diag {kind.Key} x{kind.Count()}: {kind.First().GetMessage()}");
    }
}
