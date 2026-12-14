using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModernToolsListTests
{
    private const string Lower =
        """{"name":"fixture.alpha","description":"Lower case.","inputSchema":{"type":"object"}}""";

    private const string Upper =
        """{"name":"fixture.Mid","description":"Upper case sorts first.","inputSchema":{"type":"object"}"""
        + ""","outputSchema":{ "type" : "object" }}""";

    private const string Zeta =
        """{"name":"fixture_zeta","description":"Last by name.","inputSchema":{"type":"object","properties":"""
        + """{"text":{"type":"string","description":"what to say"}},"required":["text"]}}""";

    private const string Tail =
        ""","ttlMs":60000,"cacheScope":"public","_meta":{"io.modelcontextprotocol/"""
        + """serverInfo":{"name":"pin-server","version":"1.2.3"}}}}""";

    private static readonly Dictionary<string, string> Schemas =
        new() { [DiscoveryFixtureHost.Upper] = """{ "type" : "object" }""" };

    private static ApiLiteMcpHostRegistration Fixture =>
        DiscoveryFixtureHost.Registration(DiscoveryFixtureHost.Three, Schemas);

    private sealed class Refusing : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) => Task.FromResult(false);
    }

    private static string Listed(params string[] tools) =>
        """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","tools":["""
        + string.Join(",", tools) + "]" + Tail;

    private static async Task<string[]> NamesAsync(DiscoveryRig rig, bool modern = true)
    {
        var reply = modern ? await rig.ModernAsync(DiscoveryRig.List) : await rig.LegacyAsync(DiscoveryRig.List);
        using var document = JsonDocument.Parse(reply.Body);
        return
        [
            .. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(tool => tool.GetProperty("name").GetString()!),
        ];
    }

    private static McpRuntimeTool Runtime(string name, McpToolAccess? access = null) =>
        McpWiringProbe.Runtime(name, new McpToolSecurity(access ?? McpToolAccess.Public));

    [Fact(DisplayName = "[UC-042] [APIL-93 AC3] modern tools/list is the golden result, ordinal by name, each tool "
                        + "with the bytes of its legacy entry, and no nextCursor")]
    public async Task Modern_list_is_ordinal_by_name()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var reply = await rig.ModernAsync(DiscoveryRig.List);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Listed(Upper, Lower, Zeta), reply.Body);
    }

    [Fact(DisplayName = "[UC-042] [APIL-93 AC6] on the same host the legacy tools/list keeps the catalogue order and "
                        + "carries no modern field")]
    public async Task Legacy_list_keeps_the_catalogue_order()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var reply = await rig.LegacyAsync(DiscoveryRig.List);

        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":1,"result":{"tools":[""" + string.Join(",", Zeta, Lower, Upper) + "]}}",
            reply.Body);
    }

    [Fact(DisplayName = "[UC-042] [APIL-93 AC3] two identical calls answer identical bytes")]
    public async Task Two_calls_answer_the_same_bytes()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var first = await rig.ModernAsync(DiscoveryRig.List);
        var second = await rig.ModernAsync(DiscoveryRig.List);

        Assert.Equal(200, first.Status);
        Assert.Equal(first, second);
    }

    [Fact(DisplayName = "[UC-040][UC-047] [APIL-93 AC2] a tool added through the registry is in the next modern "
                        + "tools/list, in its ordinal place, and a removed one is gone")]
    public async Task A_runtime_tool_appears_in_the_next_list()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);
        var before = await NamesAsync(rig);

        rig.Registry.Add(Runtime("fixture.beta"));
        var added = await NamesAsync(rig);
        rig.Registry.Remove(DiscoveryFixtureHost.Lower);
        var removed = await NamesAsync(rig);

        Assert.Equal(["fixture.Mid", "fixture.alpha", "fixture_zeta"], before);
        Assert.Equal(["fixture.Mid", "fixture.alpha", "fixture.beta", "fixture_zeta"], added);
        Assert.Equal(["fixture.Mid", "fixture.beta", "fixture_zeta"], removed);
    }

    [Fact(DisplayName = "[SEC][UC-042] [APIL-93] a runtime tool that is not Public stays unlisted on the modern path "
                        + "too, so a list marked public holds nothing protected")]
    public async Task A_protected_runtime_tool_is_not_listed()
    {
        await using var rig = await DiscoveryRig.StartAsync(
            Fixture, services: services => services.AddSingleton<IAuthorizer, Refusing>());

        rig.Registry.Add(Runtime("fixture.secret", McpToolAccess.Authenticated));
        rig.Registry.Add(Runtime("fixture.admin", McpToolAccess.Permission("admin")));

        Assert.Equal(["fixture.Mid", "fixture.alpha", "fixture_zeta"], await NamesAsync(rig));
    }

    [Fact(DisplayName = "[UC-042] [APIL-93] a host with no tool answers an empty modern list")]
    public async Task An_empty_catalogue_lists_nothing()
    {
        await using var rig = await DiscoveryRig.StartAsync(DiscoveryFixtureHost.Registration([]));

        var reply = await rig.ModernAsync(DiscoveryRig.List);

        GoldenJson.AssertByteExact(Listed(), reply.Body);
    }

    [Fact(DisplayName = "[UC-042] [APIL-93] an output schema nested as deep as the legacy list carries is listed on "
                        + "the modern path too")]
    public async Task A_deep_output_schema_is_listed()
    {
        const int depth = 61;
        var schema = string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "1" + new string('}', depth);
        await using var rig = await DiscoveryRig.StartAsync(
            DiscoveryFixtureHost.Registration(
                [new("deep", "deep", [])], new Dictionary<string, string> { ["deep"] = schema }));

        var legacy = await rig.LegacyAsync(DiscoveryRig.List);
        var modern = await rig.ModernAsync(DiscoveryRig.List);

        Assert.Equal((200, 200), (legacy.Status, modern.Status));
        Assert.Contains("\"outputSchema\":" + schema, legacy.Body, StringComparison.Ordinal);
        Assert.Contains("\"outputSchema\":" + schema, modern.Body, StringComparison.Ordinal);
    }
}
