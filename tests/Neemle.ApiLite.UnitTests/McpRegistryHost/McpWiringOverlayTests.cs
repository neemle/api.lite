using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringOverlayTests
{
    private const string User = "11111111-2222-3333-4444-555555555555";

    private sealed class Named : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => User;
    }

    private sealed record Marker(string Value);

    [Fact(DisplayName = "[APIL-79][UC-047] added Public tools are in the next tools/list in ordinal order and a call "
                        + "reaches the handler with the facts of the request")]
    public async Task An_added_tool_is_listed_and_called()
    {
        await using var rig = await McpWiringRig.StartAsync(services =>
        {
            services.AddSingleton<IAuthenticator>(new Named());
            services.AddSingleton(new Marker("from the host"));
        });
        var seen = new List<string?>();
        Assert.Equal(McpWiringProbe.GeneratedNames, await rig.ListedAsync());

        rig.Registry.Add(McpWiringProbe.Runtime("zz_last"));
        rig.Registry.Add(McpWiringProbe.Runtime(
            "gen_beta",
            handler: call =>
            {
                seen.AddRange(
                [
                    call.Name, call.RpcId, call.Caller.UserId, call.Arguments.GetRawText(),
                    call.Services.GetRequiredService<Marker>().Value,
                ]);
                return McpWiringProbe.Answer(call, "beta ran");
            },
            args: new McpToolArgumentSpec("n", "integer", true, null)));
        rig.Registry.Add(McpWiringProbe.Runtime("a_first"));

        Assert.Equal(
            ["a_first", "gen_alpha", "gen_beta", "gen_mid", "gen_zeta", "zz_last"], await rig.ListedAsync());
        Assert.Equal(McpWire.ToolText("3", "beta ran"), await rig.CallAsync("gen_beta", """{"n":7}"""));
        Assert.Equal(["gen_beta", "3", User, """{"n":7}""", "from the host"], seen);
        Assert.Empty(rig.Probe.Dispatched);
    }

    [Fact(DisplayName = "[APIL-79][UC-047] a removed runtime tool and a removed generated tool leave tools/list and "
                        + "answer -32601 without reaching a handler")]
    public async Task A_removed_tool_is_unknown()
    {
        await using var rig = await McpWiringRig.StartAsync();
        var ran = 0;
        foreach (var name in new[] { "run_a", "run_b", "run_c" })
            rig.Registry.Add(McpWiringProbe.Runtime(name, handler: call =>
            {
                ran++;
                return McpWiringProbe.Answer(call, call.Name);
            }));

        rig.Registry.Remove("run_b");
        rig.Registry.Remove("gen_zeta");

        Assert.Equal(["gen_alpha", "gen_mid", "run_a", "run_c"], await rig.ListedAsync());
        Assert.Equal(McpWiringRig.Unknown("run_b"), await rig.CallAsync("run_b"));
        Assert.Equal(McpWiringRig.Unknown("gen_zeta"), await rig.CallAsync("gen_zeta"));
        Assert.Equal(0, ran);
        Assert.Empty(rig.Probe.Dispatched);
        Assert.Equal("generated gen_mid", McpWiringRig.Text(await rig.CallAsync("gen_mid")));
    }

    [Fact(DisplayName = "[APIL-79][UC-047] a replaced generated tool shows its new text and schema, validates against "
                        + "them and is still dispatched by the host")]
    public async Task A_replaced_generated_tool_uses_the_new_schema()
    {
        await using var rig = await McpWiringRig.StartAsync();

        rig.Registry.Replace(new McpRuntimeTool(
            McpRegistryFixtures.Spec("gen_alpha", "new alpha", new McpToolArgumentSpec("key", "integer", true, "k")),
            "{\"type\":\"string\"}", null, null));

        Assert.Contains(
            """
            {"name":"gen_alpha","description":"new alpha","inputSchema":{"type":"object","properties":{"key":
            {"type":"integer","description":"k"}},"required":["key"]},"outputSchema":{"type":"string"}}
            """.ReplaceLineEndings(""),
            await rig.ListAsync());
        Assert.Contains("Unknown argument for tool", McpWiringRig.Text(await rig.CallAsync("gen_alpha", """{"id":"x"}""")));
        Assert.Contains("Missing required argument", McpWiringRig.Text(await rig.CallAsync("gen_alpha")));
        Assert.Empty(rig.Probe.Dispatched);
        Assert.Equal("generated gen_alpha", McpWiringRig.Text(await rig.CallAsync("gen_alpha", """{"key":5}""")));
        Assert.Equal(["gen_alpha"], rig.Probe.Dispatched);
    }

    [Fact(DisplayName = "[APIL-79][UC-047] a replaced runtime tool shows its new schema and output schema and runs its "
                        + "new handler")]
    public async Task A_replaced_runtime_tool_runs_the_new_handler()
    {
        await using var rig = await McpWiringRig.StartAsync();
        rig.Registry.Add(McpWiringProbe.Runtime("run", args: new McpToolArgumentSpec("old", "string", true, null)));

        rig.Registry.Replace(McpWiringProbe.Runtime(
            "run", handler: call => McpWiringProbe.Answer(call, "second"),
            args: new McpToolArgumentSpec("new", "boolean", true, null)) with { OutputSchema = "{\"type\":\"array\"}" });

        var listed = await rig.ListAsync();
        Assert.Contains("\"properties\":{\"new\":{\"type\":\"boolean\"}},\"required\":[\"new\"]", listed);
        Assert.Contains("\"outputSchema\":{\"type\":\"array\"}", listed);
        Assert.Contains("Unknown argument for tool", McpWiringRig.Text(await rig.CallAsync("run", """{"old":"1"}""")));
        Assert.Equal("second", McpWiringRig.Text(await rig.CallAsync("run", """{"new":true}""")));
    }
}
