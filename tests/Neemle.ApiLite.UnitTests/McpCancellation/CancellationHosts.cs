using System.Text.Json;

namespace Neemle.ApiLite.Tests;

// What a fixture host saw: the order of the Dispatch overrides it entered and the token the new overload was given.
internal sealed class CancellationTrace
{
    internal List<string> Entered { get; } = [];

    internal CancellationToken? Token { get; set; }
}

internal static class CancellationHosts
{
    internal const string OldTool = "old_tool";
    internal const string NewTool = "new_tool";

    internal static readonly IReadOnlyList<McpToolSpec> Catalogue =
    [
        new(OldTool, "reaches the old Dispatch", []),
        new(NewTool, "reaches the new Dispatch", []),
    ];

    internal static Task<string> Text(string id, string text) => Task.FromResult(McpWire.ToolText(id, text));

    // A host written before the token existed: it overrides the six-parameter Dispatch and nothing else.
    internal sealed class OldOnly(CancellationTrace trace) : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => CancellationHosts.Catalogue;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            trace.Entered.Add("old:" + name);
            return Text(id, "old " + name);
        }
    }

    // A host that overrides the overload with the token only.
    internal sealed class NewOnly(CancellationTrace trace) : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => CancellationHosts.Catalogue;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
            CancellationToken cancellationToken)
        {
            trace.Entered.Add("new:" + name);
            trace.Token = cancellationToken;
            return Text(id, "new " + name);
        }
    }

    // Both orders in one host: the overload with the token takes NewTool and hands every other name to the base, whose
    // default body is the old Dispatch, which takes OldTool.
    internal sealed class Both(CancellationTrace trace) : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => CancellationHosts.Catalogue;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
            CancellationToken cancellationToken)
        {
            if (name != NewTool) return base.Dispatch(name, services, caller, id, userId, arguments, cancellationToken);
            trace.Entered.Add("new:" + name);
            trace.Token = cancellationToken;
            return Text(id, "new " + name);
        }

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            trace.Entered.Add("old:" + name);
            return Text(id, "old " + name);
        }
    }
}
