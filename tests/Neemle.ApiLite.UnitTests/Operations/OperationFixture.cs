using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class OperationFixture
{
    internal const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;

        [assembly: ApiRoutePrefix("/api/reading")]
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(Reading.Access),
            Reach = nameof(Reading.Access.OrgReach), Permission = nameof(Reading.Access.OrgPermission))]
        [assembly: ApiLiteGate(typeof(Reading.OrgAdminAttribute), Model = "orgId",
            Method = nameof(Reading.Access.OrgAdmin))]
        [assembly: ApiLiteDenialAudit(typeof(Reading.Audit), nameof(Reading.Audit.Record))]

        namespace Reading
        {
            public sealed class OrgAdminAttribute : Attribute { }

            public sealed class Access
            {
                public Task<bool> OrgReach(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> OrgAdmin(Guid caller, Guid id) => Task.FromResult(true);
                public Task<bool> OrgPermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
            }

            public sealed class Audit
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid orgId) =>
                    Task.CompletedTask;
            }

            public sealed record Note(string Text);

            [ApiController("orgs/{orgId}")]
            public sealed class OrgsController
            {
                [Authorize(Scheme = "bearer")]
                [OrgAdmin]
                [RequirePermission("org.write")]
                [AuditPermissionDenial("org", "write")]
                [McpTool("orgs.write", Mask = "no org", EntryMask = " no entry ",
                    PublishedRefusals = new[] { "closed", "full" })]
                [Put("notes/{noteId}")]
                public Task<Outcome<Note>> Write(
                    [CurrentUser] Guid user, Guid orgId, long noteId, [ApiParam("words", MaxLength = 4)] string? q,
                    IReadOnlyList<string> tags, HttpContext context, CancellationToken token,
                    [CurrentPat] string? pat, Note body) => null!;
            }

            [ApiController("open")]
            public sealed class OpenController
            {
                [Get("all")]
                public Task<IResult> All() => null!;

                [Post("made")]
                public Task<IResult> Make() => null!;

                [McpTool("open.gone", PublishedRefusals = null!)]
                [Delete("gone")]
                public Task<IResult> Remove() => null!;

                public void NotAnAction() { }
            }

            [Authorize]
            [ApiController("owned")]
            public sealed class OwnedController
            {
                [Get("list")]
                public Task<IResult> List() => null!;
            }

            [ApiController("mine")]
            public sealed class MineController
            {
                [Get("me")]
                public Task<IResult> Me([CurrentUser] Guid user) => null!;
            }

            [ApiController("pairs")]
            public sealed class PairsController
            {
                [Get("{first}/x/{second}")]
                public Task<IResult> Both(string first, string second) => null!;
            }
        }
        """;

    internal static readonly string[] Controllers =
        ["OrgsController", "OpenController", "OwnedController", "MineController", "PairsController"];

    internal static CSharpCompilation Compile(string source = Source)
    {
        var references = GeneratorCompileHarness.PlatformReferences(path =>
            Path.GetFileName(path) is "Neemle.ApiLite.UnitTests.dll" or "Neemle.ApiLite.TestSupport.dll");
        var compilation = GeneratorCompileHarness.Compile(
            "OperationFixture", [GeneratorCompileHarness.Parse(source)], references);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    }

    internal static Operation[] Read(Compilation compilation, string controller)
    {
        var declarations = ModelDeclarations.Read(compilation);
        var type = compilation.GetTypeByMetadataName("Reading." + controller)!;
        return [.. OperationReader.Read(type, declarations).Select(read => read.Operation)];
    }
}
