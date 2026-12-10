// APIL-27 FULL round 2 N2-7 (pins of the params guard McpHost.Call keeps behind a small helper)
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// A tools/call names its tool in params.name. Params that are absent or not an object, a name that is absent, not a
// string or null, are answered -32602 'name' is required; a name no tool carries is -32601; neither reaches an action.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHostToolNameGuardTests
{
    private static (int Code, string Message) Rpc(string request)
    {
        Reset();
        var provider = new ServiceCollection().BuildServiceProvider();
        using var document = JsonDocument.Parse(request);
        var wire = DeclaredFixture.Registration.Create(provider)
            .AnswerAsync(
                "tools/call", document.RootElement.Clone(), "9", new McpCaller(null), provider, new ApiLiteOptions())
            .GetAwaiter().GetResult();
        using var answer = JsonDocument.Parse(wire);
        var error = answer.RootElement.GetProperty("error");
        Assert.Equal(0, McpSecurityFixtures.Ran);
        return (error.GetProperty("code").GetInt32(), error.GetProperty("message").GetString()!);
    }

    [Theory(DisplayName = "[APIL-27][N2-7] params that carry no usable tool name are -32602 'name' is required")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":null}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":[]}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":"open.ping"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"arguments":{}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":null}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":5}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":{"x":1}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":["open.ping"]}}""")]
    public void A_missing_or_malformed_name_is_invalid_params(string request)
    {
        var (code, message) = Rpc(request);

        Assert.Equal(-32602, code);
        Assert.Equal(McpJsonRpc.ToolNameRequired, message);
    }

    [Fact(DisplayName = "[APIL-27][N2-7] a string name no tool carries is -32601 Unknown MCP tool, naming it")]
    public void An_unknown_name_is_method_not_found()
    {
        var (code, message) = Rpc("""{"jsonrpc":"2.0","id":9,"method":"tools/call","params":{"name":"no.such"}}""");

        Assert.Equal(-32601, code);
        Assert.Equal("Unknown MCP tool: no.such", message);
    }
}
