namespace Neemle.ApiLite.Tests;

// The members the [McpToolHost] classes of compiled fixtures share, as source text. Each fragment begins and ends
// with a line break, so it splices into a fixture's raw string where the member lines stood.
internal static class McpHostSource
{
    internal const string Arg = """

        private sealed record Arg(
            string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

        """;

    // The declarations of the two shorter records as one line, for sources joined from plain strings.
    internal const string ArgHintedLine =
        "private sealed record Arg(string Name, string Type, bool Required, string? Hint = null);\n";

    internal const string ArgBareLine = "private sealed record Arg(string Name, string Type, bool Required);\n";

    internal const string ArgHinted = "\n" + ArgHintedLine;

    internal const string Req = """

        private static Arg Req(string n, string? hint = null) => new(n, "string", true, hint);

        """;

    internal const string Opt = """

        private static Arg Opt(string n, string? hint = null) => new(n, "string", false, hint);

        """;

    internal const string Run = """

        public Task<string>? Run(
            string name, IServiceProvider scope, McpCaller pat, string id, Guid userId,
            System.Text.Json.JsonElement arguments) =>
            GeneratedTool(name, scope, pat, id, userId, arguments);

        """;

    internal const string Stamp = """

        public void Stamp(Guid tenantId, Guid scopeId) { }

        """;

    internal const string CallerAudit = """

        public Task Audit(
            McpCaller pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
            Task.CompletedTask;

        """;

    internal const string PatAudit = """

        public Task Audit(Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
            Task.CompletedTask;

        """;

    internal const string TokenAudit = """

        public Task Audit(Token token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
            Task.CompletedTask;

        """;

    internal const string ObjectAudit = """

        public Task Audit(object token, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
            Task.CompletedTask;

        """;

    internal const string GuidAudit = """

        public Task Audit(Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
            Task.CompletedTask;

        """;

    private const string ToolTable = """

        private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
        {

        """;

    internal const string OtherToolReq = ToolTable + """
            ("other.tool", "a tool this fixture does not generate", [Req("id")]),
        };

        """;

    internal const string OtherToolNew = ToolTable + """
            ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
        };

        """;

    internal const string PatOptionalTools = PatAudit + ArgHinted + Opt + ToolTable;

    internal const string OtherToolOptional = """

            ("other.tool", "an entry so the register is never empty", [Opt("q", "what to search for")]),
        };

        """;

    internal const string Catalogue = """

        protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

        """;

    internal const string OutputSchemas = """

        protected override IReadOnlyDictionary<string, string> OutputSchemas => GeneratedOutputSchemas();

        """;

    internal const string Dispatch = """

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
            System.Text.Json.JsonElement arguments) =>
            GeneratedTool(name, services, caller, id, userId, arguments);

        """;

    // Whole member sets of the hosts several fixtures declare alike.

    internal const string CallerRequiredHost = CallerAudit + Run + Arg + Req + OtherToolReq;

    internal const string CallerHost = CallerAudit + Run + Arg + OtherToolNew;

    internal const string TokenHost = TokenAudit + Stamp + Arg + Req + OtherToolReq;

    internal const string ObjectHost = ObjectAudit + Stamp + Arg + Req + OtherToolReq;

    internal const string PatHost = PatAudit + Arg + OtherToolNew;

    internal const string RunOnlyHost = Run + Arg + OtherToolNew;

    internal const string StampedHost = GuidAudit + Stamp;

    internal const string DerivedSchemaHost = Catalogue + OutputSchemas + Dispatch;

    internal const string DerivedHost = Catalogue + Dispatch;
}
