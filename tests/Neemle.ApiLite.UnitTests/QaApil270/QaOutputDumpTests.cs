using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// QA APIL-270, throwaway: writes every generated source and diagnostic of several consumer shapes, so that the base
// generator's output and the head's can be compared byte for byte.
public sealed class QaOutputDumpTests
{
    private const string Gated = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Qa.Access),
            Reach = nameof(Qa.Access.CanAccessTenant), Permission = nameof(Qa.Access.TenantPermission))]
        [assembly: ApiLiteModel("scopeId", typeof(Guid), typeof(Qa.Access),
            Reach = nameof(Qa.Access.CanAccessScope), Parent = "tenantId", ParentOf = nameof(Qa.Access.ScopeTenantId))]
        [assembly: ApiLiteModel("numId", typeof(int), typeof(Qa.Access), Reach = nameof(Qa.Access.CanNum))]
        [assembly: ApiLiteModel("lngId", typeof(long), typeof(Qa.Access), Reach = nameof(Qa.Access.CanLng))]
        [assembly: ApiLiteModel("txtId", typeof(string), typeof(Qa.Access), Reach = nameof(Qa.Access.CanTxt))]
        [assembly: ApiLiteDenialAudit(typeof(Qa.Audit), nameof(Qa.Audit.Record))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "notes.write")]
        //FACTS

        namespace Qa
        {
            public sealed class Access
            {
                public Task<bool> CanAccessTenant(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> CanAccessScope(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> TenantPermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
                public Task<Guid?> ScopeTenantId(Guid id) => Task.FromResult<Guid?>(id);
                public Task<bool> CanNum(Guid caller, int id) => Task.FromResult(true);
                public Task<bool> CanLng(Guid caller, long id) => Task.FromResult(true);
                public Task<bool> CanTxt(Guid caller, string id) => Task.FromResult(true);
            }

            public sealed class Facts
            {
                public Guid? TenantId { get; set; }
                public Guid? ScopeId { get; set; }
                public int? NumId { get; set; }
                public long? LngId { get; set; }
                public string? TxtId { get; set; }
                public static Facts Of(HttpContext context) => new();
            }

            public sealed class Audit
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid tenantId) =>
                    Task.CompletedTask;
            }

            public static class Actor
            {
                public static IDisposable EnterUser(Guid user) => null!;
            }

            public sealed class UniqueViolation : Exception { }

            public sealed record Token(string Owner);
            public sealed record Note(string Text);

            [ApiController]
            public sealed class G
            {
                [Authorize] [Get("t/{tenantId}")]
                public Task<IResult> T(Guid tenantId, int? page, [CurrentUser] Guid user) => null!;
                [Authorize] [Get("tc/{TenantId}")]
                public Task<IResult> Tc([ApiParam("tenantId", Format = "uuid")] Guid tenantId) => null!;
                [Authorize] [Get("s/{scopeId}")]
                public Task<IResult> S(Guid scopeId, [CurrentUser] string user) => null!;
                [Authorize] [Get("n/{numId}/{other}")]
                public Task<IResult> N(int numId, [ApiParam("o", Minimum = 1)] int other) => null!;
                [Authorize] [Get("l/{lngId}")]
                public Task<IResult> L([ApiParam("l", Maximum = 9)] long lngId) => null!;
                [Authorize] [Get("x/{txtId}")]
                public Task<IResult> X([ApiParam("x", MaxLength = 9)] string txtId) => null!;
                [Authorize] [RequirePermission("tenant.read")] [AuditPermissionDenial("tenant", "read")]
                [Get("report/{tenantId}")]
                public Task<IResult> Report(Guid tenantId, string q) => null!;
                [Authorize] [RequirePermission("scope.delete")]
                [AuditPermissionDenial("rule", "delete", EntityIdRouteParameter = "ruleId")]
                [Delete("s/{scopeId}/rules/{ruleId}")]
                public Task<IResult> Delete(Guid scopeId, Guid ruleId, bool hard) => null!;
                [RequirePermission("notes.write")] [Post("notes")]
                public Task<IResult> Write(Note body, decimal? price) => null!;
                [Authorize] [Get("pat/{n}")]
                public Task<IResult> Pat(string n, [CurrentPat] Token? a, [CurrentPat] Token b) => null!;
                [Get("both")]
                public Task<IResult> Both([CurrentUser] [CurrentPat] string who) => null!;
                [Get("inert")]
                public Task<IResult> Inert(
                    [CurrentUser] [ApiParam("u", MinLength = 1)] string u, [CurrentPat] [ApiParam("p")] Token p) =>
                    null!;
                [Post("body/{n}")]
                public Task<IResult> Body(string n, Note note, [CurrentUser] Guid user) => null!;
            }
        }
        """;

    private const string FactsLine = "[assembly: ApiLiteFacts(typeof(Qa.Facts))]";

    private const string Stj = """
        namespace Fx
        {
            [System.Text.Json.Serialization.JsonSerializable(typeof(string))]
            public partial class Ctx : System.Text.Json.Serialization.JsonSerializerContext
            {
                public Ctx(System.Text.Json.JsonSerializerOptions? options) : base(options) { }
                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;
                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(System.Type type) => null;
            }
        }
        """;

    private static BuildProperties Properties(params (string Key, string Value)[] values) => new(
        values.ToDictionary(v => "build_property." + v.Key, v => v.Value, StringComparer.Ordinal));

    [Fact]
    public void Dump()
    {
        var into = Environment.GetEnvironmentVariable("QA_DUMP_DIR");
        Assert.False(string.IsNullOrEmpty(into), "QA_DUMP_DIR is not set");

        var custom = Properties(
            ("ApiLiteActorEnter", "global::Qa.Actor.EnterUser"),
            ("ApiLiteUniqueViolationCatch", "catch (global::Qa.UniqueViolation)"));
        var stj = Properties(("ApiLiteJson", "stj"));
        var typed = Properties(("ApiLiteJson", "stj"), ("ApiLiteRunnerTypedHandlers", "true"));

        Write(into!, "matrix", BuildProperties.None, QaMatrix.Fixture(QaMatrix.Keyword));
        Write(into!, "matrix-custom", custom, QaMatrix.Fixture(QaMatrix.Keyword));
        Write(into!, "matrix-typed", typed, QaMatrix.Fixture(QaMatrix.Keyword));
        Write(into!, "gated-facts", custom, Gated.Replace("//FACTS", FactsLine));
        Write(into!, "gated-nofacts", BuildProperties.None, Gated);
        Write(into!, "gated-stj-context", stj, Gated, Stj);
        Write(into!, "gated-stj-nocontext", stj, Gated);
    }

    private static void Write(string root, string name, BuildProperties properties, params string[] sources)
    {
        var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
        var references = GeneratorCompileHarness.PlatformReferences(path =>
            Path.GetFileName(path) is "Neemle.ApiLite.UnitTests.dll" or "Neemle.ApiLite.TestSupport.dll");
        var compilation = CSharpCompilation.Create(
            "QaDump", sources.Select(s => CSharpSyntaxTree.ParseText(s)), references,
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var generators = typeof(ApiGenerator).Assembly.GetTypes()
            .Where(t => typeof(IIncrementalGenerator).IsAssignableFrom(t) && !t.IsAbstract)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (IIncrementalGenerator)Activator.CreateInstance(t)!)
            .ToArray();

        var driver = GeneratorCompileHarness.NewDriver(properties, generators)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        foreach (var result in driver.GetRunResult().Results)
        {
            Assert.Null(result.Exception);
            foreach (var source in result.GeneratedSources)
                File.WriteAllText(Path.Combine(folder, source.HintName), source.SourceText.ToString());
        }

        File.WriteAllText(Path.Combine(folder, "_input-errors.txt"), Told(compilation.GetDiagnostics()));
        File.WriteAllText(Path.Combine(folder, "_generator-diagnostics.txt"), Told(diagnostics, all: true));
        File.WriteAllText(Path.Combine(folder, "_output-errors.txt"), Told(output.GetDiagnostics()));
    }

    private static string Told(IEnumerable<Diagnostic> diagnostics, bool all = false)
    {
        var text = new StringBuilder();
        foreach (var d in diagnostics.Where(d => all || d.Severity == DiagnosticSeverity.Error))
            text.Append(d.Severity).Append(' ').Append(d.Id).Append(' ').Append(d.GetMessage())
                .Append(' ').Append(d.Location.GetLineSpan().StartLinePosition).Append('\n');
        return text.ToString();
    }
}
