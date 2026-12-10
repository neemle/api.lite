using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

// The declaring host the write-audit rows share: two models (each with a Reach, so a private tool that names one never
// needs more), the success-audit declaration, a recording audit service that finishes later than it is called, and the
// tools whose rows these rows are. Every value the audit row carries has its own number, so a parameter read from the
// wrong member, or by position, shows in the row.
internal static class WriteAuditHosts
{
    internal const string Declaration = "[assembly: ApiLiteWriteAudit(typeof(WaAudit), nameof(WaAudit.Record))]\n";

    internal const string Models = """
        [assembly: ApiLiteModel("orgId", typeof(Guid), typeof(WaAccess), Reach = nameof(WaAccess.OrgReach))]
        [assembly: ApiLiteModel("projectId", typeof(int), typeof(WaAccess), Reach = nameof(WaAccess.ProjectReach))]

        """;

    internal const string Types = """
        public static class WaLog
        {
            public static readonly List<string> Entries = [];
            public static readonly HashSet<string> Denied = [];
            public static bool Throw;

            public static void Reset()
            {
                Entries.Clear();
                Denied.Clear();
                Throw = false;
                WaAct.Ran = 0;
                WaAct.Mode = "ok";
            }
        }

        public sealed record WaRow(Guid Id, Guid OrgId, int ProjectId, string Title);

        public sealed record WaWrap(WaRow Item);

        public static class WaView
        {
            public static string Render(WaRow row) => row.Title;
            public static string Render(WaWrap wrap) => wrap.Item.Title;
        }

        public static class WaAct
        {
            public static readonly Guid RowId = Guid.Parse("44444444-4444-4444-4444-444444444444");
            public static readonly Guid RowOrg = Guid.Parse("55555555-5555-5555-5555-555555555555");
            public const int RowProject = 7;

            public static int Ran;
            public static string Mode = "ok";

            public static Task<Outcome<WaRow>> Row()
            {
                Ran++;
                return Task.FromResult(Mode switch
                {
                    "forbidden" => Outcome<WaRow>.Forbidden("no"),
                    "notfound" => Outcome<WaRow>.NotFound("gone"),
                    "invalid" => Outcome<WaRow>.Invalid("bad"),
                    "empty" => Outcome<WaRow>.Ok(null!),
                    _ => Outcome<WaRow>.Ok(new WaRow(RowId, RowOrg, RowProject, "done")),
                });
            }

            public static async Task<Outcome<WaWrap>> Wrapped()
            {
                var row = await Row();
                return row.Value is null ? Outcome<WaWrap>.Fail(row.Error!.Value) : Outcome<WaWrap>.Ok(new WaWrap(row.Value));
            }
        }

        public sealed class WaAccess
        {
            public Task<bool> OrgReach(Guid caller, Guid id) => Ask("org:" + id);
            public Task<bool> ProjectReach(Guid caller, int id) => Ask("project:" + id);

            private static Task<bool> Ask(string call)
            {
                WaLog.Entries.Add("reach:" + call);
                return Task.FromResult(!WaLog.Denied.Contains(call));
            }
        }

        public sealed class WaAudit
        {
            public async Task Record(
                string action, int projectId, Guid orgId, Guid entityId, string entityType, Guid actor)
            {
                await Task.Delay(100);
                if (WaLog.Throw) throw new InvalidOperationException("audit store is down");
                WaLog.Entries.Add($"audit:{actor}:{entityType}:{entityId}:{action}:o={orgId};p={projectId}");
            }
        }

        """;

    private const string Tools = """
        [Authorize]
        public class WaTools
        {
            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("w.create", Description = "d", Mask = "Masked", View = typeof(WaView), StampFrom = ".",
                Audit = "item created")]
            public Task<Outcome<WaRow>> Create(Guid orgId) => WaAct.Row();

            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("w.nested", Description = "d", Mask = "Masked", View = typeof(WaView), StampFrom = "Item",
                Audit = "item moved")]
            public Task<Outcome<WaWrap>> Nested(Guid orgId) => WaAct.Wrapped();

            [McpAccess(McpAccessClass.Bound, Model = "orgId", Arg = "orgId")]
            [McpTool("w.read", Description = "d", Mask = "Masked", View = typeof(WaView))]
            public Task<Outcome<WaRow>> Read(Guid orgId) => WaAct.Row();
        }
        """;

    internal static string Source(string tools = Tools, string declaration = Declaration, string types = Types) =>
        ModelMcpRun.Source(tools, Models + declaration, types);

    internal static readonly Lazy<ModelMcpRun.Built> Shared = new(() => ModelMcpRun.Compile(Source(), loaded: true));

    internal static string Tool(
        string attributes, string signature = "Task<Outcome<WaRow>> Make(Guid orgId) => WaAct.Row();",
        string view = "WaView") =>
        "[Authorize]\npublic class WaOne\n{\n    [McpAccess(McpAccessClass.Bound, Model = \"orgId\", Arg = \"orgId\")]\n"
        + "    [McpTool(\"w.one\", Description = \"d\", Mask = \"Masked\", View = typeof(" + view + ")" + attributes + ")]\n"
        + "    public " + signature + "\n}\n";

    internal sealed class Session
    {
        internal static readonly Guid Caller = Guid.Parse("99999999-9999-9999-9999-999999999999");
        internal static readonly Guid Org = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

        private readonly ServiceProvider provider;
        private readonly ModelMcpRun.Built built;

        internal Session(ModelMcpRun.Built built, bool audit = true)
        {
            this.built = built;
            var services = new ServiceCollection().AddSingleton(Type("WaAccess"));
            if (audit) services.AddSingleton(Type("WaAudit"));
            provider = services.BuildServiceProvider();
            Type("WaLog").GetMethod("Reset")!.Invoke(null, null);
        }

        internal List<string> Entries => (List<string>)Type("WaLog").GetField("Entries")!.GetValue(null)!;

        internal List<string> Rows => [.. Entries.Where(e => e.StartsWith("audit:", StringComparison.Ordinal))];

        internal int Ran => (int)Type("WaAct").GetField("Ran")!.GetValue(null)!;

        internal void Mode(string mode) => Type("WaAct").GetField("Mode")!.SetValue(null, mode);

        internal void Throw() => Type("WaLog").GetField("Throw")!.SetValue(null, true);

        internal void Deny(string call) =>
            ((HashSet<string>)Type("WaLog").GetField("Denied")!.GetValue(null)!).Add(call);

        internal McpSecurityHarness.Answer Call(string tool) =>
            Read(built.Registration.Create(provider)
                .AnswerAsync(
                    "tools/call", Request(tool), "2", new McpCaller(Caller.ToString()), provider,
                    new ApiLiteOptions())
                .GetAwaiter().GetResult());

        private static McpSecurityHarness.Answer Read(string wire) => McpSecurityHarness.Read(wire);

        private static JsonElement Request(string tool)
        {
            using var request = JsonDocument.Parse(
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
                + "\",\"arguments\":{\"orgId\":\"" + Org + "\"}}}");
            return request.RootElement.Clone();
        }

        private Type Type(string name) => built.Assembly.GetType(name)!;
    }
}
