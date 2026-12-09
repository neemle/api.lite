using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringSnapshotTests
{
    private static readonly TimeSpan FailureDetector = TimeSpan.FromSeconds(10);

    private static McpRuntimeTool Version(string argument, string answer) => McpWiringProbe.Runtime(
        "swap", handler: call => McpWiringProbe.Answer(call, answer),
        args: new McpToolArgumentSpec(argument, "string", true, null));

    [Fact(DisplayName = "[APIL-79][UC-047] a call in flight keeps its tool while a later request sees the mutation")]
    public async Task A_call_in_flight_is_not_changed_by_a_mutation()
    {
        await using var rig = await McpWiringRig.StartAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Registry.Add(McpWiringProbe.Runtime(
            "swap",
            handler: async call =>
            {
                entered.SetResult();
                await release.Task;
                return McpWire.ToolText(call.RpcId, "old " + call.Arguments.GetProperty("before").GetString());
            },
            args: new McpToolArgumentSpec("before", "string", true, null)));

        var inFlight = rig.CallAsync("swap", """{"before":"1"}""");
        await entered.Task.WaitAsync(FailureDetector);
        rig.Registry.Replace(Version("after", "new"));
        var later = await rig.CallAsync("swap", """{"after":"2"}""");
        release.SetResult();

        Assert.Equal("new", McpWiringRig.Text(later));
        Assert.Equal("old 1", McpWiringRig.Text(await inFlight.WaitAsync(FailureDetector)));
    }

    [Theory(DisplayName = "[APIL-79][UC-047] a mutation made between the snapshot and the dispatch of a call changes "
                          + "neither its schema nor its handler")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_mutation_between_validation_and_dispatch_is_not_seen(bool remove)
    {
        await using var rig = await McpWiringRig.StartAsync();
        rig.Registry.Add(Version("before", "old"));
        rig.Probe.OnAuthenticationAsked = () =>
        {
            rig.Probe.OnAuthenticationAsked = null;
            if (remove) rig.Registry.Remove("swap");
            else rig.Registry.Replace(Version("after", "new"));
        };

        var answer = await rig.CallAsync("swap", """{"before":"1"}""");

        Assert.Equal("old", McpWiringRig.Text(answer));
        var next = await rig.CallAsync("swap", """{"before":"1"}""");
        if (remove) Assert.Equal(McpWiringRig.Unknown("swap"), next);
        else Assert.Contains("Unknown argument for tool", McpWiringRig.Text(next));
    }

    [Fact(DisplayName = "[APIL-79][UC-047] tools/list answers from the one snapshot taken before it renders")]
    public async Task Tools_list_reads_one_snapshot()
    {
        await using var rig = await McpWiringRig.StartAsync();
        rig.Registry.Add(McpWiringProbe.Runtime("late") with { OutputSchema = "{\"type\":\"object\",\"x\":1}" });
        rig.Probe.OnSchemasRead = () =>
        {
            rig.Probe.OnSchemasRead = null;
            rig.Registry.Remove("late");
        };

        var during = await rig.ListAsync();
        var after = await rig.ListAsync();

        Assert.Contains("\"name\":\"late\"", during);
        Assert.Contains("\"outputSchema\":{\"type\":\"object\",\"x\":1}", during);
        Assert.DoesNotContain("late", after);
    }

    [Fact(DisplayName = "[APIL-79] the validation index is built once per registry version")]
    public async Task The_index_is_built_once_per_version()
    {
        await using var rig = await McpWiringRig.StartAsync();
        await rig.CallAsync("gen_mid");
        await rig.CallAsync("gen_mid");
        Assert.Equal(0, rig.Cache.Builds);

        rig.Registry.Add(Version("before", "old"));
        await rig.ListAsync();
        Assert.Equal(0, rig.Cache.Builds);
        await rig.CallAsync("swap", """{"before":"1"}""");
        await rig.CallAsync("gen_mid");
        Assert.Equal(1, rig.Cache.Builds);

        rig.Registry.Replace(Version("after", "new"));
        Assert.Equal("new", McpWiringRig.Text(await rig.CallAsync("swap", """{"after":"1"}""")));
        await rig.CallAsync("gen_mid");
        Assert.Equal(2, rig.Cache.Builds);

        rig.Registry.Remove("swap");
        await rig.CallAsync("gen_mid");
        Assert.Equal(2, rig.Cache.Builds);
    }

    [Fact(DisplayName = "[SEC][UC-047] an index is not reused for a host whose catalogue differs: a tool this request "
                        + "does not declare stays unknown")]
    public async Task A_different_catalogue_is_not_served_a_held_index()
    {
        await using var rig = await McpWiringRig.StartAsync();
        rig.Registry.Add(McpWiringProbe.Runtime("run"));
        Assert.Equal("generated gen_zeta", McpWiringRig.Text(await rig.CallAsync("gen_zeta")));

        rig.Probe.Catalogue = [.. McpWiringProbe.Generated.Where(x => x.Name != "gen_zeta")];

        Assert.Equal(McpWiringRig.Unknown("gen_zeta"), await rig.CallAsync("gen_zeta"));
        Assert.Equal(["gen_zeta"], rig.Probe.Dispatched);
        Assert.Equal(2, rig.Cache.Builds);
    }

    [Fact(DisplayName = "[APIL-79] two versions with equal tools are two builds")]
    public void The_version_is_part_of_the_cache_key()
    {
        var cache = new McpIndexCache();

        var first = cache.For(1, McpWiringProbe.Generated);
        var same = cache.For(1, [.. McpWiringProbe.Generated]);
        var next = cache.For(2, McpWiringProbe.Generated);

        Assert.Same(first, same);
        Assert.NotSame(first, next);
        Assert.Equal(2, cache.Builds);
    }
}
