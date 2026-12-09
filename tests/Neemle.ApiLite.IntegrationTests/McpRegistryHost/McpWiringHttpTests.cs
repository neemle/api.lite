using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class McpWiringHttpTests : IAsyncLifetime
{
    private sealed class Host : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue =>
        [
            new("base_two", "generated two", []),
            new("base_one", "generated one", []),
        ];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, "generated " + name));
    }

    private LoopbackMcpHost host = null!;
    private HttpClient client = null!;
    private int ran;

    private IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    public async Task InitializeAsync()
    {
        host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(false));
                services.AddApiLite();
            },
            routes => McpEndpoint.Map(
                routes, new("apil79.http", nameof(Host), _ => new Host()), new ApiLiteOptions()));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    private McpRuntimeTool Tool(
        string name, string description, McpToolAccess access, params McpToolArgumentSpec[] args) =>
        new(
            new McpToolSpec(name, description, args), null, new McpToolSecurity(access),
            call =>
            {
                ran++;
                return Task.FromResult(McpWire.ToolText(call.RpcId, description));
            });

    private async Task<JsonElement> PostAsync(string body)
    {
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/mcp", content);
        Assert.Equal(200, (int)response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private async Task<JsonElement[]> ListAsync() =>
    [
        .. (await PostAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""))
            .GetProperty("result").GetProperty("tools").EnumerateArray(),
    ];

    private async Task<string[]> NamesAsync() =>
        [.. (await ListAsync()).Select(x => x.GetProperty("name").GetString()!)];

    private Task<JsonElement> CallAsync(string name, string arguments = "{}") => PostAsync(
        $$$"""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"{{{name}}}","arguments":{{{arguments}}}}}""");

    private static string Text(JsonElement answer) =>
        answer.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;

    [Fact(DisplayName = "[APIL-79][UC-047] over HTTP an added Public tool is in the next tools/list in ordinal order "
                        + "and tools/call reaches its handler")]
    public async Task An_added_tool_is_listed_and_called()
    {
        Assert.Equal(["base_two", "base_one"], await NamesAsync());

        Registry.Add(Tool("zulu", "zulu ran", McpToolAccess.Public));
        Registry.Add(Tool("alfa", "alfa ran", McpToolAccess.Public));

        Assert.Equal(["alfa", "base_one", "base_two", "zulu"], await NamesAsync());
        Assert.Equal("alfa ran", Text(await CallAsync("alfa")));
        Assert.Equal(1, ran);
    }

    [Fact(DisplayName = "[APIL-79][UC-047] over HTTP a removed runtime tool and a removed generated tool are omitted "
                        + "and answer -32601")]
    public async Task A_removed_tool_is_unknown()
    {
        Registry.Add(Tool("gone", "gone ran", McpToolAccess.Public));
        Registry.Remove("gone");
        Registry.Remove("base_two");

        Assert.Equal(["base_one"], await NamesAsync());
        foreach (var name in new[] { "gone", "base_two" })
        {
            var error = (await CallAsync(name)).GetProperty("error");
            Assert.Equal(-32601, error.GetProperty("code").GetInt32());
            Assert.Equal("Unknown MCP tool: " + name, error.GetProperty("message").GetString());
        }

        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[APIL-79][UC-047] over HTTP a replaced tool shows its new description and schema and its "
                        + "arguments are validated against them")]
    public async Task A_replaced_tool_uses_the_new_schema()
    {
        Registry.Add(Tool("swap", "first", McpToolAccess.Public, new McpToolArgumentSpec("a", "string", true, null)));
        Registry.Replace(
            Tool("swap", "second", McpToolAccess.Public, new McpToolArgumentSpec("b", "integer", true, null)));

        var listed = (await ListAsync()).Single(x => x.GetProperty("name").GetString() == "swap");

        Assert.Equal("second", listed.GetProperty("description").GetString());
        Assert.Equal(
            """{"type":"object","properties":{"b":{"type":"integer"}},"required":["b"]}""",
            listed.GetProperty("inputSchema").GetRawText());
        Assert.Contains("Unknown argument for tool", Text(await CallAsync("swap", """{"a":"x"}""")));
        Assert.Equal(0, ran);
        Assert.Equal("second", Text(await CallAsync("swap", """{"b":2}""")));
    }

    [Fact(DisplayName = "[SEC][UC-047] over HTTP a tool that is not Public is not listed and an anonymous call is "
                        + "Unauthorized without reaching its handler")]
    public async Task A_protected_tool_is_hidden_and_unauthorized()
    {
        Registry.Add(Tool("signed_in", "signed in", McpToolAccess.Authenticated));
        Registry.Add(Tool("permitted", "permitted", McpToolAccess.Permission("things.read")));
        Registry.Add(Tool("open", "open ran", McpToolAccess.Public));

        Assert.Equal(["base_one", "base_two", "open"], await NamesAsync());
        foreach (var name in new[] { "signed_in", "permitted" })
        {
            var answer = await CallAsync(name);
            Assert.True(answer.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal("Unauthorized", Text(answer));
            var structured = answer.GetProperty("result").GetProperty("structuredContent");
            Assert.Equal("forbidden", structured.GetProperty("kind").GetString());
        }

        Assert.Equal(0, ran);
    }
}
