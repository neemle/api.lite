// APIL-27 FULL round 2 N2-2 (DEV rows around the reviewer artifact A15)
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The JSON-RPC 'method' of a request is a string. Whatever else it holds is an invalid request answered -32600, for a
// notification and for a request with an id alike, and nothing is dispatched; an absent or null method is what it was.
[Trait("Layer", "Unit")]
public sealed class McpJsonRpcMethodKindTests
{
    private static async Task<(JsonElement Answer, int Dispatches, string? Method)> Serve(string body)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        using var response = new MemoryStream();
        ctx.Response.Body = response;
        var dispatches = 0;
        string? seen = null;

        var result = await McpJsonRpc.ServeAsync(ctx, (method, _, id) =>
        {
            dispatches++;
            seen = method;
            return Task.FromResult(McpWire.RpcError(id, -32601, $"Method not found: {method}"));
        });
        await result.ExecuteAsync(ctx);

        var text = Encoding.UTF8.GetString(response.ToArray());
        return (text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone(), dispatches, seen);
    }

    [Theory(DisplayName = "[APIL-27][N2-2] a method that is not a string is the invalid request (-32600, id null) "
        + "and is not dispatched, whether the request carries an id or not")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":5}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":true}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":false}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":[]}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":{}}""")]
    [InlineData("""{"jsonrpc":"2.0","method":1.5}""")]
    [InlineData("""{"jsonrpc":"2.0","method":["tools/call"]}""")]
    public async Task A_method_that_is_not_a_string_is_an_invalid_request(string body)
    {
        var (answer, dispatches, _) = await Serve(body);

        Assert.Equal(-32600, answer.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, answer.GetProperty("id").ValueKind);
        Assert.Equal(0, dispatches);
    }

    [Theory(DisplayName = "[APIL-27][N2-2] an absent method and a null method are dispatched as they were: the "
        + "method is null")]
    [InlineData("""{"jsonrpc":"2.0","id":7}""")]
    [InlineData("""{"jsonrpc":"2.0","id":7,"method":null}""")]
    public async Task An_absent_or_null_method_is_dispatched_as_before(string body)
    {
        var (answer, dispatches, method) = await Serve(body);

        Assert.Equal(1, dispatches);
        Assert.Null(method);
        Assert.Equal(-32601, answer.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact(DisplayName = "[APIL-27][N2-2] a string method is dispatched unchanged")]
    public async Task A_string_method_is_dispatched()
    {
        var (_, dispatches, method) = await Serve("""{"jsonrpc":"2.0","id":7,"method":"ping"}""");

        Assert.Equal(1, dispatches);
        Assert.Equal("ping", method);
    }
}
