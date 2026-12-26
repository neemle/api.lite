using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class DuplicateEventParameterTests(SweepHost sweep)
{
    [Fact(DisplayName = "[SEC] a duplicate cursor cannot hide an invalid value")]
    public async Task Invalid_first_cursor_is_refused()
    {
        const string body =
            """{"jsonrpc":"2.0","id":1,"method":"events/list","params":{"cursor":7,"cursor":"ok"}}""";

        var request = SweepHost.Request(HttpMethod.Post, "/mcp", SweepHost.Utf8(ModernMeta.Complete(body)));
        request.Headers.Add(SecHeaderAuthenticator.Header, SweepHost.User);
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", "events/list");

        var answer = await (await sweep.Mcp()).Send(request);

        Assert.Equal(400, answer.Status);
        Assert.Contains("\"code\":-32602", answer.Text, StringComparison.Ordinal);
        Assert.False(answer.Ran);
    }
}
