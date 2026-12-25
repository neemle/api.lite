namespace Neemle.ApiLite.Tests;

internal static class PublicToolDeclarations
{
    internal const string Audit = "[assembly: ApiLiteWriteAudit(typeof(WriteLog), nameof(WriteLog.Record))]\n";

    internal const string Types = """
        public static partial class Marker
        {
            public static List<string> Rows { get; } = [];
        }

        public static class Actor
        {
            public static IDisposable EnterUser(Guid userId)
            {
                Marker.Rows.Add("actor:" + userId);
                return new System.IO.MemoryStream();
            }
        }

        public sealed record Written(Guid Id);

        public static class WrittenView
        {
            public static string Render(Written written) => "written";
        }

        public sealed class WriteLog
        {
            public Task Record(Guid actor, string entityType, Guid entityId, string action)
            {
                Marker.Rows.Add("audit:" + actor);
                return Task.CompletedTask;
            }
        }

        public sealed class OpenController
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("open.read", Description = "read", Mask = "Unavailable", View = typeof(WrittenView))]
            public Task<Outcome<Written>> Read() => Ran("read", Outcome<Written>.Ok(new Written(Guid.Empty)));

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("open.write", Description = "write", Mask = "Unavailable", View = typeof(WrittenView),
                StampFrom = ".", Audit = "note written")]
            public Task<Outcome<Written>> Write() => Ran("write", Outcome<Written>.Ok(new Written(Guid.Empty)));

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("open.refused", Description = "refused", Mask = "Unavailable", View = typeof(WrittenView),
                AuditDenial = "note read", DenialArg = "itemId")]
            public Task<Outcome<Written>> Refused(Guid itemId) => Ran("refused", Outcome<Written>.Forbidden("no"));

            private static Task<Outcome<Written>> Ran(string what, Outcome<Written> outcome)
            {
                Marker.Rows.Add(what);
                return Task.FromResult(outcome);
            }
        }

        public partial class WhoMcp
        {
            public Task<string> OwnEndpoint(IServiceProvider services, string tool, string subject, Guid user) =>
                GeneratedTool(tool, services, new McpCaller(subject), "2", user,
                System.Text.Json.JsonDocument.Parse("{}").RootElement)!;

            [McpDenialRows("note")]
            private Task AuditDenial(
                McpCaller caller, Guid userId, Guid itemId, string entity, string operation,
                (string, string?)[] facts)
            {
                Marker.Rows.Add("denial:" + userId);
                return Task.CompletedTask;
            }
        }

        """;
}
