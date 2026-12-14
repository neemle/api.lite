using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Fixture = Neemle.ApiLite.Tests.GeneratedDiscoveryFixture;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class GeneratedDiscoveryTests
{
    private static async Task<(string Capabilities, string List, string[] Names)> ReadAsync(
        ApiLiteMcpHostRegistration registration)
    {
        await using var rig = await DiscoveryRig.StartAsync(
            registration, services: services => services.RemoveAll<IMcpToolRegistry>());
        using var discover = JsonDocument.Parse((await rig.ModernAsync(DiscoveryRig.Discover)).Body);
        var body = (await rig.ModernAsync(DiscoveryRig.List)).Body;
        using var list = JsonDocument.Parse(body);
        return (
            discover.RootElement.GetProperty("result").GetProperty("capabilities").GetRawText(),
            body,
            [
                .. list.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                    .Select(tool => tool.GetProperty("name").GetString()!),
            ]);
    }

    [Fact(DisplayName = "[UC-040] [APIL-93 AC2] a new [McpTool] on a controller is in the capabilities and the modern "
                        + "tools/list of the next build, with no registration line")]
    public async Task A_new_generated_tool_appears_with_no_registration()
    {
        var one = await ReadAsync(Fixture.Build(Fixture.Alpha));
        var two = await ReadAsync(Fixture.Build(Fixture.AlphaWithOneMore));

        Assert.Equal(["alpha.read"], one.Names);
        Assert.Equal(["alpha.count", "alpha.read"], two.Names);
        Assert.Equal(("""{"tools":{}}""", """{"tools":{}}"""), (one.Capabilities, two.Capabilities));
    }

    [Fact(DisplayName = "[UC-042] [APIL-93 AC3] two controllers declared in either order list the same bytes, ordinal "
                        + "by name")]
    public async Task Declaration_order_does_not_order_the_list()
    {
        var zuluFirst = await ReadAsync(Fixture.Build(Fixture.Zulu, Fixture.Alpha));
        var alphaFirst = await ReadAsync(Fixture.Build(Fixture.Alpha, Fixture.Zulu));

        Assert.Equal(["alpha.read", "zulu.read"], zuluFirst.Names);
        Assert.Equal(["alpha.read", "zulu.read"], alphaFirst.Names);
        Assert.Equal(zuluFirst.List, alphaFirst.List);
    }
}
