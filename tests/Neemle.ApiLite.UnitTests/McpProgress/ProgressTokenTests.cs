using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProgressTokenTests
{
    private static readonly string Edge = "\"" + new string('a', McpProgressToken.MaxLength - 2) + "\"";

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC1] the token is a string or a number, echoed as the client wrote "
                          + "it; anything else is no token")]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":\"abc\"}}}", "\"abc\"")]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":7}}}", "7")]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":1.5e3}}}", "1.5e3")]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":\"a\\u00e9\"}}}", "\"a\\u00e9\"")]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":{}}}}", null)]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":[1]}}}", null)]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":true}}}", null)]
    [InlineData("{\"params\":{\"_meta\":{\"progressToken\":null}}}", null)]
    [InlineData("{\"params\":{\"_meta\":{}}}", null)]
    [InlineData("{\"params\":{\"_meta\":\"x\"}}", null)]
    [InlineData("{\"params\":{}}", null)]
    [InlineData("{\"params\":[]}", null)]
    [InlineData("{}", null)]
    [InlineData("[]", null)]
    public void The_token_is_read_from_params_meta(string request, string? token)
    {
        using var document = JsonDocument.Parse(request);

        Assert.Equal(token, McpProgressToken.Read(document.RootElement));
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-106 AC1] a token of 256 characters of JSON is kept and one more is no "
                        + "token")]
    public void The_token_has_a_length_bound()
    {
        using var kept = JsonDocument.Parse("{\"params\":{\"_meta\":{\"progressToken\":" + Edge + "}}}");
        using var over = JsonDocument.Parse(
            "{\"params\":{\"_meta\":{\"progressToken\":\"" + new string('a', McpProgressToken.MaxLength - 1) + "\"}}}");

        Assert.Equal(Edge, McpProgressToken.Read(kept.RootElement));
        Assert.Null(McpProgressToken.Read(over.RootElement));
    }

    [Theory(DisplayName = "[SEC][UC-043] [APIL-106 AC1 AC2] a call asks for progress only with a token, an "
                          + "event-stream Accept and a request id that is a string or a number")]
    [InlineData("1", "text/event-stream", true)]
    [InlineData("\"x\"", "*/*", true)]
    [InlineData("1", "application/json", false)]
    [InlineData("1", "text/event-stream;q=0", false)]
    [InlineData("1", null, false)]
    [InlineData("null", "text/event-stream", false)]
    [InlineData("{}", "text/event-stream", false)]
    public void A_call_asks_for_progress(string id, string? accept, bool asked)
    {
        var context = new DefaultHttpContext();
        if (accept is not null) context.Request.Headers.Accept = accept;
        using var document = JsonDocument.Parse("{\"params\":{\"_meta\":{\"progressToken\":\"t\"}}}");
        var call = new McpModernCall(context, "tools/call", id, document.RootElement, new McpCaller(null));

        Assert.Equal(asked ? "\"t\"" : null, McpProgressCall.Token(call));
    }
}
