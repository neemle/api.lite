using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class CurrentUserEmissionTests
{
    private const string Declarations = """
        [assembly: ApiLiteModel("docId", typeof(Guid), typeof(DocAccess), Permission = nameof(DocAccess.Permit))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(DocAccess))]
        [assembly: ApiLiteModel("pageId", typeof(Guid), typeof(DocAccess), Parent = "noteId",
            ParentOf = nameof(DocAccess.NoteOf))]
        [assembly: ApiLiteDenialAudit(typeof(NoteAudit), nameof(NoteAudit.Record))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p.read")]

        """;

    private const string Types = """
        public sealed class DocAccess
        {
            public Task<bool> Permit(Guid caller, Guid id, string permission) => Task.FromResult(true);

            public Task<Guid?> NoteOf(Guid id) => Task.FromResult<Guid?>(id);
        }

        public sealed class NoteAudit
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string attempted) => Task.CompletedTask;
        }

        """;

    private const string Members = """
        [Get("me")] public Task<IResult> Me([CurrentUser] Guid userId) => null!;
        [Get("name")] public Task<IResult> Name([CurrentUser] string userId) => null!;
        [Authorize] [Get("plain")] public Task<IResult> Plain() => null!;
        [RequirePermission("p.read")] [Get("allowed")] public Task<IResult> Allowed() => null!;
        [RequirePermission("p.read")] [Get("doc/{docId}")] public Task<IResult> Doc(Guid docId) => null!;
        [Authorize] [Get("open/{docId}")] public Task<IResult> Open(Guid docId) => null!;
        [RequirePermission("p.read")] [AuditPermissionDenial("note", "read")] [Get("note/{noteId}")]
        public Task<IResult> Note(Guid noteId) => null!;
        [RequirePermission("p.read")] [Get("page/{pageId}")] public Task<IResult> Page(Guid pageId) => null!;
        """;

    private static readonly Lazy<string> Emitted =
        new(() => ModelRestRun.Endpoints(Members, Declarations, Types));

    [Theory(DisplayName = "[SEC][UC-031] the refusal of a subject that is not a GUID is emitted on the endpoints that "
        + "need the current user as a GUID and on no other, and no endpoint parses the subject unguarded")]
    [InlineData("me", true)]
    [InlineData("doc/{docId}", true)]
    [InlineData("note/{noteId}", true)]
    [InlineData("name", false)]
    [InlineData("plain", false)]
    [InlineData("allowed", false)]
    [InlineData("open/{docId}", false)]
    [InlineData("page/{pageId}", false)]
    public void The_refusal_follows_the_guid_sites(string route, bool refuses)
    {
        var action = ModelRestRun.Action(Emitted.Value, route);

        Assert.Equal(refuses, action.Contains("!global::System.Guid.TryParse(__uid, out var __cu_guid)"));
        Assert.Equal(refuses, action.Contains(CurrentUserRefusal.Text));
        Assert.DoesNotContain("Guid.Parse(__uid)", action);
    }
}
