using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// UC-041 NFR: no extra pass over the request body. The body is parsed once, for the era decision, and handed to the
// serving path; the counter sits at the one parse seam (McpJsonRpc.ParseBody).
[Trait("Layer", "Unit")]
public sealed class EraParseOnceTests
{
    private const string Version = "MCP-Protocol-Version";
    private const string ToolsList = """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""";
    private const string Broken = """{"jsonrpc":"2.0","id":7,"method":""";

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] the router parses a valid and an invalid body exactly once on Legacy, "
                          + "Modern and Both (in-memory router)")]
    [InlineData(McpEras.Legacy, ToolsList, null)]
    [InlineData(McpEras.Legacy, Broken, null)]
    [InlineData(McpEras.Both, ToolsList, null)]
    [InlineData(McpEras.Both, Broken, null)]
    [InlineData(McpEras.Both, ToolsList, "2026-07-28")]
    [InlineData(McpEras.Both, Broken, "2026-07-28")]
    [InlineData(McpEras.Modern, ToolsList, "2026-07-28")]
    [InlineData(McpEras.Modern, Broken, "2026-07-28")]
    [InlineData(McpEras.Modern, ToolsList, null)]
    public async Task A_body_is_parsed_once_by_the_router(McpEras eras, string body, string? version)
    {
        var parses = new StrongBox<int>();

        await new EraRig().RunAsync(
            eras, body, version is null ? null : [(Version, [version]), ("Mcp-Method", ["tools/list"])], parses: parses);

        Assert.Equal(1, parses.Value);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] an empty body is parsed once as well (and answered as a parse error)")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task An_empty_body_is_parsed_once(McpEras eras)
    {
        var parses = new StrongBox<int>();

        await new EraRig().RunAsync(eras, "", parses: parses);

        Assert.Equal(1, parses.Value);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a body that is not valid UTF-8 is never parsed")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task A_body_that_is_not_utf8_is_not_parsed(McpEras eras)
    {
        var parses = new StrongBox<int>();

        await new EraRig().RunAsync(eras, null, requestBody: new MemoryStream([0xFF, 0xFE, 0x7B]), parses: parses);

        Assert.Equal(0, parses.Value);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] over HTTP through the real endpoint a body is parsed exactly once on "
                          + "Legacy, Modern and Both, served or not")]
    [InlineData(McpEras.Legacy, ToolsList, null, 200)]
    [InlineData(McpEras.Legacy, Broken, null, 200)]
    [InlineData(McpEras.Both, ToolsList, null, 200)]
    [InlineData(McpEras.Both, Broken, null, 200)]
    [InlineData(McpEras.Both, ToolsList, "2026-07-28", 200)]
    [InlineData(McpEras.Both, Broken, "2026-07-28", 400)]
    [InlineData(McpEras.Modern, ToolsList, "2026-07-28", 200)]
    [InlineData(McpEras.Modern, Broken, "2026-07-28", 400)]
    [InlineData(McpEras.Modern, ToolsList, null, 400)]
    public async Task A_body_is_parsed_once_by_the_endpoint(McpEras eras, string body, string? version, int status)
    {
        var parses = new StrongBox<int>();
        await using var host = await StartAsync(eras, parses);
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                version is null ? body : ModernMeta.Complete(body), Encoding.UTF8, "application/json"),
        };
        if (version is not null) request.Headers.TryAddWithoutValidation(Version, version);
        if (version is not null) request.Headers.TryAddWithoutValidation("Mcp-Method", "tools/list");

        using var response = await client.SendAsync(request);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(1, parses.Value);
    }

    private static Task<LoopbackMcpHost> StartAsync(McpEras eras, StrongBox<int> parses)
    {
        var options = new ApiLiteOptions();
        LegacyPinHost.Configure(options);
        options.Mcp.Eras = eras;
        var rig = new EraRig();
        return LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddSingleton(rig.Methods);
                services.AddApiLite();
            },
            routes =>
            {
                routes.Use((context, next) =>
                {
                    context.Items[McpJsonRpc.ParseCountItem] = parses;
                    return next(context);
                });
                McpEndpoint.Map(routes, LegacyPinHost.Registration, options);
            });
    }
}
