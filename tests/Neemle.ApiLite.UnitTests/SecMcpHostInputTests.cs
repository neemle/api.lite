using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input abuse and parameter pollution on POST /mcp tools/call: every refusal happens BEFORE the
// dispatcher (the generated wrapper, so the action) is reached. The host here is a stand-in that counts dispatches.
[Trait("Layer", "Unit")]
public sealed class SecMcpHostInputTests
{
    private static readonly IReadOnlyList<McpToolSpec> Tools =
    [
        new("thing.update", "update a thing",
        [
            new("id", "string", true, null),
            new("count", "integer", false, null),
            new("note", "string", false, null),
        ]),
    ];

    public static TheoryData<string, string> Refused => new()
    {
        { """{"id":"a","id":"b"}""", "more than once" },
        { """{"id":"a","isAdmin":true}""", "Unknown argument" },
        { """{"id":"a","__proto__":{"x":1}}""", "Unknown argument" },
        { """{"id":"a","constructor":"x"}""", "Unknown argument" },
        { """{"id":"a","count":true}""", "Wrong type for argument" },
        { """{"id":["a"]}""", "Wrong type for argument" },
        { """{"count":1}""", "Missing required argument" },
        { """{"id":"a","count":1.5}""", "Unusable numeric argument" },
        { """{"id":"a","count":99999999999999999999999}""", "Unusable numeric argument" },
    };

    [Theory(DisplayName = "[SEC][UC-009] duplicated, unknown, wrong-kind, missing and unusable arguments are refused "
                          + "with a tool error and the action behind the dispatcher is never reached")]
    [MemberData(nameof(Refused))]
    public async Task A_polluted_argument_set_is_refused_before_dispatch(string arguments, string expected)
    {
        var host = new ProbeHost();

        var answer = await host.Call("thing.update", arguments);

        Assert.Equal(0, host.Dispatched);
        using var doc = JsonDocument.Parse(answer);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Contains(expected, result.GetProperty("content")[0].GetProperty("text").GetString(),
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-009] a well-formed call is dispatched exactly once, so the refusals above are the "
                        + "checks and not a host that refuses everything")]
    public async Task A_well_formed_call_is_dispatched_once()
    {
        var host = new ProbeHost();

        var answer = await host.Call("thing.update", """{"id":"a","count":2,"note":"n"}""");

        Assert.Equal(1, host.Dispatched);
        Assert.Contains("ran", answer, StringComparison.Ordinal);
    }

    public static TheoryData<string> NamelessCalls => new()
    {
        """{"jsonrpc":"2.0","id":1,"method":"tools/call"}""",
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":[]}""",
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"arguments":{}}}""",
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":null}}""",
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":["thing.update"]}}""",
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":7}}""",
    };

    [Theory(DisplayName = "[SEC][UC-009] a call whose tool name is absent, null or not a string answers -32602 and "
                          + "is never dispatched")]
    [MemberData(nameof(NamelessCalls))]
    public async Task A_call_without_a_usable_name_is_refused(string request)
    {
        var host = new ProbeHost();

        var answer = await host.Answer(request);

        Assert.Equal(0, host.Dispatched);
        using var doc = JsonDocument.Parse(answer);
        Assert.Equal(-32602, doc.RootElement.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Theory(DisplayName = "[SEC][UC-009] an undeclared tool name is answered -32601 with the name inside ONE escaped "
                          + "string and is never dispatched")]
    [InlineData("nope")]
    [InlineData("thing.update\"}],\"admin\":true,\"x\":[{\"y\":\"")]
    [InlineData("../../etc/passwd")]
    [InlineData("tool\0null\u2028")]
    public async Task An_undeclared_tool_name_is_echoed_escaped(string name)
    {
        var host = new ProbeHost();

        var answer = await host.Call(name, "{}");

        Assert.Equal(0, host.Dispatched);
        using var doc = JsonDocument.Parse(answer);
        var error = doc.RootElement.GetProperty("error");
        Assert.Equal(-32601, error.GetProperty("code").GetInt32());
        Assert.Equal("Unknown MCP tool: " + name, error.GetProperty("message").GetString());
    }

    [Theory(DisplayName = "[SEC][UC-010] a caller id that is not a Guid is dispatched as Guid.Empty: the stated limit "
                          + "of UC-010 (identifiers are the application's), never parsed from other text")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("admin")]
    [InlineData("../etc/passwd")]
    [InlineData("1; DROP TABLE users")]
    public async Task A_non_guid_caller_id_reaches_the_dispatcher_as_guid_empty(string? caller)
    {
        var host = new ProbeHost();

        await host.Call("thing.update", """{"id":"a"}""", caller);

        Assert.Equal(Guid.Empty, host.LastUser);
    }

    [Fact(DisplayName = "[SEC][UC-010] a Guid caller id reaches the dispatcher unchanged")]
    public async Task A_guid_caller_id_reaches_the_dispatcher_unchanged()
    {
        var host = new ProbeHost();
        var caller = Guid.Parse("44444444-4444-4444-4444-444444444444");

        await host.Call("thing.update", """{"id":"a"}""", caller.ToString());

        Assert.Equal(caller, host.LastUser);
    }

    [Theory(DisplayName = "[SEC][UC-010] the default host refuses a Bound or Resolved tool and admits only TenantFree: "
                          + "nothing tenant-scoped is reachable until the host decides")]
    [InlineData(McpTenancyClass.Bound, true)]
    [InlineData(McpTenancyClass.Resolved, true)]
    [InlineData(McpTenancyClass.TenantFree, false)]
    public async Task The_default_host_admits_only_tenant_free_tools(McpTenancyClass scope, bool refused)
    {
        var admitted = await new ProbeHost().Admit(scope);

        Assert.Equal(refused, admitted is not null);
        if (refused) Assert.Contains("admits no tenancy", admitted, StringComparison.Ordinal);
    }

    private sealed class ProbeHost : McpHost
    {
        public int Dispatched { get; private set; }

        public Guid LastUser { get; private set; }

        protected override IReadOnlyList<McpToolSpec> Catalogue => Tools;

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            Dispatched++;
            LastUser = userId;
            return Task.FromResult(McpWire.ToolText(id, "ran"));
        }

        public Task<string?> Admit(McpTenancyClass scope) =>
            AdmitTenancy(null!, "1", Guid.Empty, scope, null, null, null, null);

        public Task<string> Call(string tool, string arguments, string? caller = null) =>
            Answer(RequestFor(tool, arguments), caller);

        public Task<string> Answer(string request, string? caller = null)
        {
            using var doc = JsonDocument.Parse(request);
            var root = doc.RootElement.Clone();
            return AnswerAsync("tools/call", root, "1", new McpCaller(caller), null!, new ApiLiteOptions());
        }
    }

    private static string RequestFor(string tool, string arguments) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":"
        + JsonSerializer.Serialize(tool) + ",\"arguments\":" + arguments + "}}";
}
