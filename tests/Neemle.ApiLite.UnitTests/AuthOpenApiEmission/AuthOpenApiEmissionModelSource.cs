using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class AuthOpenApiEmissionModelSource
{
    private const string Declarations = """
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p")]
        [assembly: ApiLiteModel("shelfId", typeof(Guid), typeof(Library), Reach = nameof(Library.CanReadShelf))]
        [assembly: ApiLiteModel("bookId", typeof(Guid), typeof(Library), Parent = "shelfId",
            ParentOf = nameof(Library.ShelfOfBook))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(Library), Permission = nameof(Library.NotePermission))]
        [assembly: ApiLiteGate(typeof(KeeperAttribute), Model = "noteId", Method = nameof(Library.Keeps))]

        """;

    private const string Types = """
        public sealed class KeeperAttribute : Attribute { }

        public sealed class Library
        {
            public Task<bool> CanReadShelf(Guid caller, Guid id) => Task.FromResult(true);
            public Task<Guid?> ShelfOfBook(Guid id) => Task.FromResult<Guid?>(id);
            public Task<bool> NotePermission(Guid caller, Guid id, string permission) => Task.FromResult(true);
            public Task<bool> Keeps(Guid caller, Guid id) => Task.FromResult(true);
        }

        """;

    private const string Asked = """
        [Authorize] [Get("plain")] public Task<IResult> Plain() => null!;
        [Get("current")] public Task<IResult> Current([CurrentUser] Guid user) => null!;
        [RequirePermission("p")] [Get("allowed")] public Task<IResult> Permission() => null!;
        [Authorize] [Keeper] [Get("notes/{noteId}")] public Task<IResult> Gate(Guid noteId) => null!;
        [Authorize] [Get("quiet/{noteId}")] public Task<IResult> Quiet(Guid noteId) => null!;
        [Authorize] [Get("shelves/{shelfId}")] public Task<IResult> Reach(Guid shelfId) => null!;
        [Authorize] [Get("books/{bookId}")] public Task<IResult> Parent(Guid bookId) => null!;
        [Get("open")] public Task<IResult> Public() => null!;
        """;

    private const string Skipped = """
        [Authorize] [Get("quiet/{noteId}")] public Task<IResult> Quiet(Guid noteId) => null!;
        [Authorize] [Get("shelves/{shelfId}")] public Task<IResult> Reach(Guid shelfId) => null!;
        [Authorize] [Get("books/{bookId}")] public Task<IResult> Parent(Guid bookId) => null!;
        [RequirePermission("p")] [Get("allowed/{noteId}")] public Task<IResult> Permission(Guid noteId) => null!;
        """;

    private static readonly Lazy<Built> Gated = new(() => Compile(Asked, ""));

    private static readonly Lazy<Built> Ungated = new(() => Compile(Skipped, "(SkipResourceGates = true)"));

    internal sealed record Built(string Endpoints, string Paths)
    {
        internal JsonElement Responses(string name)
        {
            using var document = JsonDocument.Parse("{" + Paths + "}");
            return document.RootElement.EnumerateObject().SelectMany(p => p.Value.EnumerateObject())
                .Single(o => o.Value.GetProperty("operationId").GetString() == "C_" + name)
                .Value.GetProperty("responses").Clone();
        }
    }

    internal static Built Controller(bool skips) => skips ? Ungated.Value : Gated.Value;

    private static Built Compile(string members, string attributes)
    {
        var run = GeneratorCompileHarness.Run(
            ModelRestRun.Compile(members, Declarations, Types, attributes), new ApiGenerator(), new OpenApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return new Built(
            run.Text("ApiLite.Endpoints.g.cs"),
            SecOpenApi.Fragment(GeneratorCompileHarness.EmitAndLoad(run), "Paths"));
    }
}
