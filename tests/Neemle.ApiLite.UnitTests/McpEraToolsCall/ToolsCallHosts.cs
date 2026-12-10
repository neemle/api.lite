using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal static class ToolsCallHosts
{
    // Declares a tool no dispatcher serves: the second place an unknown tool is answered.
    internal static ApiLiteMcpHostRegistration Undispatched { get; } =
        new("apil163.undispatched", nameof(UndispatchedHost), _ => new UndispatchedHost());

    // A tool whose answer is empty: what a host returns once an admission stage has answered the response itself.
    internal static ApiLiteMcpHostRegistration Answered { get; } =
        new("apil163.answered", nameof(AnsweredHost), _ => new AnsweredHost());

    private sealed class UndispatchedHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue { get; } = [new("ghost", "Declared, never served.", [])];
    }

    private sealed class AnsweredHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue { get; } = [new("answered", "Answers nothing.", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult("");
    }
}
