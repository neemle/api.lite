using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse at the public entry point a host calls with a document it parsed itself (McpHost.
// AnswerAsync, not the library's POST /mcp framing): text that is not valid (a lone surrogate escape anywhere in the
// request) is answered -32700 before any tool argument is read, so no host reaches a lazy GetString that throws.
[Trait("Layer", "Unit")]
public sealed class SecMcpHostEntryPointTests
{
    private static readonly string U = "\\" + "u";

    private static readonly IReadOnlyList<McpToolSpec> Tools =
        [new("thing.get", "get", [new("id", "string", true, null)])];

    private const string Call = "{\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"";

    public static TheoryData<string> BadRequests => new()
    {
        Call + "thing.get\",\"arguments\":{\"id\":\"a" + U + "d800\"}}}",
        Call + "thing" + U + "dc00\",\"arguments\":{\"id\":\"a\"}}}",
        Call + "thing.get\",\"arguments\":{\"id\":\"a\"},\"x" + U + "d800\":1}}",
    };

    [Theory(DisplayName = "[SEC][UC-008] a request document holding a lone surrogate escape, handed straight to "
                          + "McpHost.AnswerAsync, is answered -32700 and no tool is dispatched")]
    [MemberData(nameof(BadRequests))]
    public async Task A_bad_request_document_is_refused_at_the_host_entry_point(string request)
    {
        var host = new CountingHost();

        var answer = await host.Answer(request);

        Assert.Equal(0, host.Dispatched);
        using var doc = JsonDocument.Parse(answer);
        Assert.Equal(-32700, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[SEC][UC-008] a well-formed request through the same entry point is dispatched once, so "
                        + "the refusals above are the text check")]
    public async Task A_well_formed_request_is_dispatched()
    {
        var host = new CountingHost();

        var answer = await host.Answer(Call + "thing.get\",\"arguments\":{\"id\":\"a\"}}}");

        Assert.Equal(1, host.Dispatched);
        Assert.Contains("ran", answer, StringComparison.Ordinal);
    }

    private sealed class CountingHost : McpHost
    {
        public int Dispatched { get; private set; }

        protected override IReadOnlyList<McpToolSpec> Catalogue => Tools;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            Dispatched++;
            return Task.FromResult(McpWire.ToolText(id, "ran"));
        }

        public Task<string> Answer(string request)
        {
            using var doc = JsonDocument.Parse(request);
            return AnswerAsync(
                "tools/call", doc.RootElement.Clone(), "1", new McpCaller(null), null!, new ApiLiteOptions());
        }
    }
}
