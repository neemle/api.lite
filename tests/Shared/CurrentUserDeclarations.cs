namespace Neemle.ApiLite.Tests;

internal static class CurrentUserDeclarations
{
    internal const string Models = """
        [assembly: ApiLiteModel("docId", typeof(Guid), typeof(DocAccess), Permission = nameof(DocAccess.Permit))]
        [assembly: ApiLiteModel("noteId", typeof(Guid), typeof(DocAccess))]
        [assembly: ApiLiteDenialAudit(typeof(NoteAudit), nameof(NoteAudit.Record))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "p.read")]

        """;

    internal const string Types = """
        public sealed class DocAccess
        {
            public List<string> Calls { get; } = [];

            public Task<bool> Permit(Guid caller, Guid id, string permission)
            {
                Calls.Add("Permit:" + caller);
                return Task.FromResult(true);
            }

            public Task<Guid?> NoteOf(Guid id) => Task.FromResult<Guid?>(id);
        }

        public sealed class NoteAudit
        {
            public List<string> Calls { get; } = [];

            public Task Record(Guid actor, string entityType, Guid entityId, string attempted)
            {
                Calls.Add("Record:" + actor);
                return Task.CompletedTask;
            }
        }

        """;
}
