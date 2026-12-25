using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Obligation a7ef010f (APIL-82 round 2, N1): the era router owns and disposes the request document, so McpModernCall.Root
// is invalid once the router returns, and the real tools/call handler builds its IResult from copied values only.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ToolsCallDisposalTests
{
    private const string Body = """{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"pin_zeta","arguments":{"text":"late"}}}""";

    [Fact(DisplayName = "[APIL-163] a7ef010f (a) the era router disposes the request document: the Root a handler "
                        + "captured throws ObjectDisposedException once ServeAsync has returned")]
    public async Task The_router_disposes_the_request_document()
    {
        JsonElement captured = default;
        var rig = new EraRig(new Dictionary<string, McpModernHandler>
        {
            ["tools/call"] = call =>
            {
                captured = call.Root;
                Assert.Equal("pin_zeta", call.Root.GetProperty("params").GetProperty("name").GetString());
                return Task.FromResult(McpEraResult.Json(200, "{}"));
            },
        });

        var answer = await rig.RunAsync(McpEras.Both, Body, [("MCP-Protocol-Version", [ToolsCallRig.ModernVersion])]);

        Assert.Equal(200, answer.Status);
        Assert.Throws<ObjectDisposedException>(() => captured.GetRawText());
        Assert.Throws<ObjectDisposedException>(() => captured.ValueKind);
    }

    [Fact(DisplayName = "[APIL-163] a7ef010f (b) the real tools/call handler's IResult touches no request element: it is "
                        + "executed after the router disposed the document and still writes the whole answer")]
    public async Task The_real_handlers_result_is_executed_after_the_document_is_disposed()
    {
        await using var provider = new ServiceCollection().AddLogging().AddApiLite().BuildServiceProvider();
        provider.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = "POST";
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(ModernMeta.Complete(Body)));
        context.Request.Headers["MCP-Protocol-Version"] = new StringValues(ToolsCallRig.ModernVersion);
        context.Request.Headers["Mcp-Method"] = new StringValues("tools/call");
        context.Request.Headers["Mcp-Name"] = new StringValues("pin_zeta");
        using var response = new MemoryStream();
        context.Response.Body = response;

        var result = await McpEraRouter.ServeAsync(
            context, McpEras.Both, provider.GetRequiredService<McpModernMethodTable>(), _ => new McpCaller(null),
            (_, _) => throw new InvalidOperationException("the legacy path must not be reached"));
        await result.ExecuteAsync(context);

        Assert.Equal(200, context.Response.StatusCode);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":5,"result":{"resultType":"complete","content":[{"type":"text","text":"echo: late"}]}}""",
            Encoding.UTF8.GetString(response.ToArray()));
    }
}
