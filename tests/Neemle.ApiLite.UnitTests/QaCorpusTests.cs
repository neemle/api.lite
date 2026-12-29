using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// THROWAWAY (APIL-218 QA): gate shapes the goldens do not hold. Nothing is asserted about the output: it is recorded,
// and the workflow compares the records of the base generator with the records of the head generator.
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
            Permission = nameof(Qa.Access.OrgPermission))]
        [assembly: ApiLiteModel("teamId", typeof(int), typeof(Qa.Access), Reach = nameof(Qa.Access.TeamReach),
            Parent = "orgKey", ParentOf = nameof(Qa.Access.OrgOfTeam))]
        [assembly: ApiLiteModel("projectId", typeof(long), typeof(Qa.Projects), Reach = nameof(Qa.Projects.ProjectReach),
            Parent = "teamId", ParentOf = nameof(Qa.Projects.TeamOfProject))]
        [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.JobReach),
            Parent = "projectId", ParentOf = nameof(Qa.Access.ProjectOfJob))]
        [assembly: ApiLiteModel("itemId", typeof(Guid), typeof(Qa.Items), Parent = "projectId",
            ParentOf = nameof(Qa.Items.ProjectOfItem))]
        [assembly: ApiLiteModel("tagId", typeof(string), typeof(Qa.Access))]
        [assembly: ApiLiteModel("plainId", typeof(Guid), typeof(Qa.Access))]
        [assembly: ApiLiteModel("seqId", typeof(int), typeof(Qa.Access), Permission = nameof(Qa.Access.SeqPermission))]
        [assembly: ApiLiteModel("deskId", typeof(Guid), typeof(Qa.Access), Reach = nameof(Qa.Access.DeskReach))]
        [assembly: ApiLiteModel("seatId", typeof(Guid), typeof(Qa.Access), Parent = "deskId",
            ParentOf = nameof(Qa.Access.DeskOfSeat))]
        [assembly: ApiLiteGate(typeof(Qa.NamedAttribute), Model = "projectId", Method = nameof(Qa.Projects.Named))]
        [assembly: ApiLiteGate(typeof(Qa.TeamGateAttribute), Model = "teamId", Method = nameof(Qa.Access.TeamEdit))]
        [assembly: ApiLiteGate(typeof(Qa.TagGateAttribute), Model = "tagId", Method = nameof(Qa.Access.TagEdit))]
        /*BROKEN*/
        /*FACTS*/
        /*AUDIT*/

        namespace Qa
        {
            public sealed class NamedAttribute(string name) : Attribute { public string Name { get; } = name; }
            public sealed class TeamGateAttribute : Attribute { }
            public sealed class TagGateAttribute : Attribute { }

            public sealed class Access
            {
                public Task<bool> OrgReach(Guid c, string id) => Task.FromResult(true);
                public Task<bool> OrgPermission(Guid c, string id, string p) => Task.FromResult(true);
                public Task<bool> TeamReach(Guid c, int id) => Task.FromResult(true);
                public Task<bool> TeamEdit(Guid c, int id) => Task.FromResult(true);
                public Task<string?> OrgOfTeam(int id) => Task.FromResult<string?>(null);
                public Task<bool> JobReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<long?> ProjectOfJob(Guid id) => Task.FromResult<long?>(null);
                public Task<bool> TagEdit(Guid c, string id) => Task.FromResult(true);
                public Task<bool> SeqPermission(Guid c, int id, string p) => Task.FromResult(true);
                public Task<bool> DeskReach(Guid c, Guid id) => Task.FromResult(true);
                public Task<Guid?> DeskOfSeat(Guid id) => Task.FromResult<Guid?>(null);
            }

            public sealed class Projects
            {
                public Task<bool> ProjectReach(Guid c, long id) => Task.FromResult(true);
                public Task<bool> Named(Guid c, long id, string name) => Task.FromResult(true);
                public Task<int?> TeamOfProject(long id) => Task.FromResult<int?>(null);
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
                public Guid? HalfId { get; set; }
                public Guid? LameId { get; set; }
                public static Facts Of(HttpContext context) => new();
            }

            public sealed class Trail
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, string orgKey,
                    int teamId, long projectId, Guid jobId, Guid itemId, string tagId, Guid deskId, int seqId) =>
                    Task.CompletedTask;
            }

            public sealed class UniqueViolation : Exception { }

            public static class Actor { public static IDisposable Enter(Guid id) => null!; }

            [ApiController("q")]
            public sealed class Routes
            {
                [Authorize][Get("orgs/{orgKey}")] public Task<IResult> Org(string orgKey) => null!;
                [Authorize][RequirePermission("p.org")][AuditPermissionDenial("org", "read")]
                [Get("orgs/{orgKey}/p")] public Task<IResult> OrgP(string orgKey) => null!;
                [Authorize][Get("teams/{teamId}")] public Task<IResult> Team(int teamId) => null!;
                [Authorize][TeamGate][RequirePermission("p.team")]
                [AuditPermissionDenial("team", "edit", EntityIdRouteParameter = "teamId")]
                [Put("teams/{teamId}")] public Task<IResult> TeamPut(int teamId) => null!;
                [Authorize][Get("projects/{projectId}")]
                public Task<IResult> Project(long projectId, [CurrentUser] Guid user) => null!;
                [Authorize][Named("rename")][RequirePermission("p.prj")]
                [AuditPermissionDenial("project", "rename", EntityIdRouteParameter = "ruleId")]
                [Put("projects/{projectId}/rules/{ruleId}")]
                public Task<IResult> Rule(long projectId, Guid ruleId) => null!;
                [Authorize][Get("jobs/{jobId}")] public Task<IResult> Job(Guid jobId, HttpContext http) => null!;
                [Authorize][RequirePermission("p.job")]
                [AuditPermissionDenial("job", "delete", EntityIdRouteParameter = "jobId")]
                [Delete("jobs/{jobId}")] public Task<IResult> JobDelete(Guid jobId) => null!;
                [RequirePermission("p.job2")][Get("jobs/{jobId}/bare")] public Task<IResult> JobBare(Guid jobId) => null!;
                [Authorize][Get("items/{itemId}")] public Task<IResult> Item(Guid itemId) => null!;
                [Authorize][RequirePermission("p.item")][AuditPermissionDenial("item", "post")]
                [Post("items/{itemId}")] public Task<IResult> ItemPost(Guid itemId, string? q) => null!;
                [Authorize][Get("tags/{tagId}")] public Task<IResult> Tag(string tagId) => null!;
                [Authorize][TagGate][RequirePermission("p.tag")][AuditPermissionDenial("tag", "x")]
                [Get("tags/{tagId}/g")] public Task<IResult> TagGated(string tagId) => null!;
                [Authorize][Get("plain/{plainId}")] public Task<IResult> Plain(Guid plainId) => null!;
                [Authorize][RequirePermission("p.seq")][AuditPermissionDenial("seq", "x")]
                [Get("seq/{seqId}")] public Task<IResult> Seq(int seqId) => null!;
                [Authorize][RequirePermission("p.seat")][AuditPermissionDenial("seat", "x")]
                [Get("seats/{seatId}")] public Task<IResult> Seat(Guid seatId) => null!;
                [Authorize][Get("orgs/{orgKey}/jobs/{jobId}")] public Task<IResult> Two(string orgKey, Guid jobId) => null!;
                [Authorize][RequirePermission("p.two")][AuditPermissionDenial("two", "x", EntityIdRouteParameter = "jobId")]
                [Get("jobs/{jobId}/orgs/{orgKey}")] public Task<IResult> TwoBack(Guid jobId, string orgKey) => null!;
                [Authorize][RequirePermission("p.free")]
                [AuditPermissionDenial("free", "x", EntityIdRouteParameter = "ruleId")]
                [Delete("free/{ruleId}")] public Task<IResult> Free(Guid ruleId) => null!;
                [Authorize][RequirePermission("p.none")][Get("none")] public Task<IResult> None() => null!;
                [Authorize][Get("halves/{halfId}")] public Task<IResult> Half(Guid halfId) => null!;
                [Authorize][Get("lames/{lameId}")] public Task<IResult> Lame(Guid lameId) => null!;
                [Authorize(Scheme = "bearer")][Get("schemed/{jobId}")] public Task<IResult> Schemed(Guid jobId) => null!;
                [Get("open/{jobId}")] public Task<IResult> Open(Guid jobId) => null!;
            }

            [Authorize]
            [ApiController("cls")]
            public sealed class Whole
            {
                [Get("teams/{teamId}")] public Task<IResult> Team(int teamId) => null!;
            }

            [ApiController("skip", SkipResourceGates = true)]
            public sealed class Skipped
            {
                [Authorize][Get("jobs/{jobId}")] public Task<IResult> Job(Guid jobId) => null!;
                [Authorize][RequirePermission("p.skip")][AuditPermissionDenial("skip", "x")]
                [Get("orgs/{orgKey}")] public Task<IResult> Org(string orgKey) => null!;
            }
        }
        """;

    private const string Facts = "[assembly: ApiLiteFacts(typeof(Qa.Facts))]";

    private const string Audit = "[assembly: ApiLiteDenialAudit(typeof(Qa.Trail), nameof(Qa.Trail.Record))]";

    private const string Broken = """
        [assembly: ApiLiteModel("lameId", typeof(Guid), typeof(Qa.Access), ParentOf = nameof(Qa.Access.DeskOfSeat))]
        [assembly: ApiLiteModel("halfId", typeof(Guid), typeof(Qa.Access), Parent = "deskId")]
        """;

    [Theory]
    [InlineData(true, true, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, true)]
    public void Record(bool facts, bool audit, bool broken, bool wrapped)
    {
        var source = Source.Replace("/*FACTS*/", facts ? Facts : "", StringComparison.Ordinal)
            .Replace("/*AUDIT*/", audit ? Audit : "", StringComparison.Ordinal)
            .Replace("/*BROKEN*/", broken ? Broken : "", StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "QaCorpus", [GeneratorCompileHarness.Parse(source)],
            GeneratorCompileHarness.PlatformReferences(path =>
                Path.GetFileName(path) is "Neemle.ApiLite.UnitTests.dll" or "Neemle.ApiLite.TestSupport.dll"));
        var properties = wrapped
            ? new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteActorEnter"] = "global::Qa.Actor.Enter",
                ["build_property.ApiLiteUniqueViolationCatch"] = "catch (global::Qa.UniqueViolation)",
            })
            : BuildProperties.None;

        var run = GeneratorCompileHarness.Run(compilation, properties, new ApiGenerator(), new OpenApiGenerator());

        QaDump.Write(compilation, run.Result, "corpus-");
        var errors = run.Output.GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage()).Distinct().ToArray();
        Console.WriteLine($"QACORPUS facts={facts} audit={audit} broken={broken} wrapped={wrapped} "
            + $"diagnostics={run.Result.Diagnostics.Length} compileErrors={errors.Length} "
            + string.Join(" | ", errors.Take(4)));
        foreach (var diagnostic in run.Result.Diagnostics.Select(d => d.Id + " " + d.GetMessage()).Distinct())
            Console.WriteLine($"QACORPUS diag broken={broken} audit={audit}: {diagnostic}");
    }
}
