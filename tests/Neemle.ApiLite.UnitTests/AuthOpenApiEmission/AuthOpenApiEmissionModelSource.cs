using System.Text.Json;
using Neemle.ApiLite.Generator;

namespace Neemle.ApiLite.Tests;

internal static class AuthOpenApiEmissionModelSource
{
    private const string Facts = "[assembly: ApiLiteFacts(typeof(OrgFacts))]";

    private const string PermissionOnly = """
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p")]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(NoteAccess),
            Permission = nameof(NoteAccess.NotePermission))]
        [assembly: ApiLiteModel("pageId", typeof(Guid), typeof(NoteAccess), Parent = "noteId",
            ParentOf = nameof(NoteAccess.NoteOfPage))]
        [assembly: ApiLiteGate(typeof(KeeperAttribute), Model = "noteId", Method = nameof(NoteAccess.Keeps))]

        """;

    private const string PermissionTypes = """
        public sealed class KeeperAttribute : Attribute { }

        public sealed class NoteAccess
        {
            public Task<bool> NotePermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
            public Task<bool> Keeps(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> NoteOfPage(Guid id) => Task.FromResult<Guid?>(id);
        }

        """;

    private const string Asked = """
        [Authorize] [Get("plain")] public Task<IResult> Plain() => null!;
        [Get("current")] public Task<IResult> Current([CurrentUser] Guid user) => null!;
        [RequirePermission("p")] [Get("allowed")] public Task<IResult> Permission() => null!;
        [Authorize] [Keeper] [Get("notes/{noteId}")] public Task<IResult> Gate(Guid noteId) => null!;
        [Authorize] [Get("quiet/{noteId}")] public Task<IResult> Quiet(Guid noteId) => null!;
        [Authorize] [Get("orgs/{orgId}")] public Task<IResult> Reach(string orgId) => null!;
        [Authorize] [Get("pages/{pageId}")] public Task<IResult> Parent(Guid pageId) => null!;
        [Get("open")] public Task<IResult> Public() => null!;
        """;

    private const string Skipped = """
        [Authorize] [Get("quiet/{noteId}")] public Task<IResult> Quiet(Guid noteId) => null!;
        [Authorize] [Get("orgs/{orgId}")] public Task<IResult> Reach(string orgId) => null!;
        [Authorize] [Get("pages/{pageId}")] public Task<IResult> Parent(Guid pageId) => null!;
        [RequirePermission("p")] [Get("allowed/{noteId}")] public Task<IResult> Permission(Guid noteId) => null!;
        """;

    private static readonly Lazy<Built> Gated = new(() => Compile(Asked, ""));

    private static readonly Lazy<Built> Ungated = new(() => Compile(Skipped, "(SkipResourceGates = true)"));

    internal sealed record Built(string Endpoints, string Paths)
    {
        internal JsonElement Responses(string name) =>
            AuthOpenApiEmissionSource.Operations(Paths)
                .Single(o => o.Body.GetProperty("operationId").GetString() == "C_" + name)
                .Body.GetProperty("responses");
    }

    internal static Built Controller(bool skips) => skips ? Ungated.Value : Gated.Value;

    private static Built Compile(string members, string attributes)
    {
        var declarations = ModelRestHosts.SecondModels.Replace(Facts, "", StringComparison.Ordinal);
        var run = ModelRestRun.Errorless(ModelRestRun.Run(
            members, declarations + PermissionOnly, ModelRestHosts.SecondTypes + PermissionTypes, attributes,
            new ApiGenerator(), new OpenApiGenerator()));
        return new Built(
            run.Text("ApiLite.Endpoints.g.cs"),
            SecOpenApi.Fragment(GeneratorCompileHarness.EmitAndLoad(run), "Paths"));
    }
}
