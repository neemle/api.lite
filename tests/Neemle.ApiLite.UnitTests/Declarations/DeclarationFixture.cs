using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class DeclarationFixture
{
    internal const string Usings = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite.Declarations;

        """;

    internal const string Host = """
        public class HostAccess
        {
            public Task<bool> OrgReach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> ProjectReach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> JobReach(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> OrgOfProject(Guid id) => Task.FromResult<Guid?>(null);
            public Task<Guid?> ProjectOfJob(Guid id) => Task.FromResult<Guid?>(null);
            public Task<bool> OrgPermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
            public Task<Guid?> OrgResolve(string kind, string idValue) => Task.FromResult<Guid?>(null);
            public Task<bool> ProjectEdit(Guid caller, Guid id) => Task.FromResult(true);
            public Task<bool> ProjectEditNamed(Guid caller, Guid id, string name) => Task.FromResult(true);
        }

        public sealed class EditGateAttribute : Attribute { }

        public sealed class NamedGateAttribute(string name) : Attribute { public string Name { get; } = name; }

        public sealed class RequestScope
        {
            public Guid? OrgId { get; set; }
            public Guid? ProjectId { get; set; }
            public Guid? JobId { get; set; }
            public static RequestScope Of(HttpContext context) => new();
        }

        public sealed class DenialSink
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string attempted, Guid orgId) =>
                Task.CompletedTask;
        }
        """;

    internal const string Models = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(HostAccess), Reach = nameof(HostAccess.OrgReach),
            Permission = nameof(HostAccess.OrgPermission), Resolve = nameof(HostAccess.OrgResolve))]
        [assembly: ApiLiteModel("projectId", typeof(Guid), typeof(HostAccess), Reach = nameof(HostAccess.ProjectReach),
            Parent = "orgId", ParentOf = nameof(HostAccess.OrgOfProject))]
        [assembly: ApiLiteModel("jobId", typeof(Guid), typeof(HostAccess), Reach = nameof(HostAccess.JobReach),
            Parent = "projectId", ParentOf = nameof(HostAccess.ProjectOfJob))]

        """;

    internal const string Everything = Models + """
        [assembly: ApiLiteGate(typeof(EditGateAttribute), Model = "projectId", Method = nameof(HostAccess.ProjectEdit))]
        [assembly: ApiLiteGate(typeof(NamedGateAttribute), Model = "projectId",
            Method = nameof(HostAccess.ProjectEditNamed))]
        [assembly: ApiLiteFacts(typeof(RequestScope))]
        [assembly: ApiLiteDenialAudit(typeof(DenialSink), nameof(DenialSink.Record))]

        """;

    private static readonly GeneratorCompileHarness.Uncompilable Unresolved = new(
        "the row declares a type that does not resolve, to show the reader passes over it",
        "CS0246 The type or namespace name 'Missing' could not be found");

    internal static CSharpCompilation Compile(
        string declarations, string types = Host, GeneratorCompileHarness.Uncompilable? doesNotCompile = null) =>
        Compile([declarations], types, doesNotCompile);

    internal static CSharpCompilation Compile(
        string[] declarationFiles, string types = Host, GeneratorCompileHarness.Uncompilable? doesNotCompile = null)
    {
        var trees = declarationFiles.Select((text, i) =>
            GeneratorCompileHarness.Parse(Usings + text, null, "Declarations" + i + ".cs")).ToList();
        trees.Add(GeneratorCompileHarness.Parse(Usings + types, null, "Types.cs"));
        var meant = declarationFiles.Any(d => d.Contains("typeof(Missing)", StringComparison.Ordinal))
            ? Unresolved
            : doesNotCompile;
        return GeneratorCompileHarness.Compile(
            "Declared", trees, GeneratorCompileHarness.PlatformReferences(), doesNotCompile: meant);
    }

    internal static ModelDeclarations Read(string declarations, string types = Host) =>
        ModelDeclarations.Read(Compile(declarations, types));

    internal static string[] Messages(ModelDeclarations declarations) =>
        [.. DeclarationDiagnostics.ToDiagnostics(declarations).Select(d => d.Id + " " + d.GetMessage())];

    internal static string[] Tokens(ModelDeclarations declarations) =>
        [.. declarations.Models.Select(m => m.Token)];
}
