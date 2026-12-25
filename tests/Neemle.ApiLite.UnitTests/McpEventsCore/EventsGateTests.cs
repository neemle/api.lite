using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using static Neemle.ApiLite.Tests.EventsCoreFixtures;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventsGateTests
{
    private const string NotFound =
        """{"jsonrpc":"2.0","id":1,"error":{"code":-32601,"message":"Method not found: events/list"}}""";

    private const string Extension = """{"io.modelcontextprotocol/events":{"listChanged":true}}""";

    private static string Extensions(string capabilities)
    {
        using var document = JsonDocument.Parse(capabilities);
        return document.RootElement.TryGetProperty("extensions", out var found) ? found.GetRawText() : "none";
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC2] with Events off events/list answers exactly the bytes of an "
                        + "unknown method: 404 and -32601, and no event type is read")]
    public async Task Events_off_answers_method_not_found()
    {
        using var rig = new EventsCoreRig(options => options.Events = false);
        rig.Registry.Add(Type("hidden"));

        var reply = await rig.ListAsync();

        Assert.Equal(404, reply.Status);
        GoldenJson.AssertByteExact(NotFound, reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC2] Events is off unless the host switches it on")]
    public void Events_is_off_by_default()
    {
        Assert.False(new McpOptions().Events);
        Assert.False(new ApiLiteOptions().Mcp.Events);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-108 AC2] events/list is not served when the host enabled the legacy "
                          + "era only, or removed the registry")]
    [InlineData(McpEras.Legacy, true)]
    [InlineData(McpEras.Both, false)]
    public async Task Not_offered_without_the_modern_era_or_a_registry(McpEras eras, bool registry)
    {
        using var rig = new EventsCoreRig(
            options => options.Eras = eras, services: registry ? null : EventsCoreRig.WithoutRegistry);

        Assert.Equal(404, (await rig.ListAsync()).Status);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC2] with Events on and the modern era events/list is served")]
    public async Task Events_on_is_served()
    {
        using var rig = new EventsCoreRig(options => options.Eras = McpEras.Modern);

        Assert.Equal(200, (await rig.ListAsync()).Status);
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC3] the extension is advertised under capabilities.extensions only with "
                          + "Events on, the modern era enabled and a registry")]
    [InlineData(true, McpEras.Both, true, true)]
    [InlineData(true, McpEras.Modern, true, true)]
    [InlineData(false, McpEras.Both, true, false)]
    [InlineData(true, McpEras.Legacy, true, false)]
    [InlineData(true, McpEras.Both, false, false)]
    public async Task The_extension_is_advertised_by_the_truth_table(
        bool events, McpEras eras, bool registry, bool advertised)
    {
        using var rig = new EventsCoreRig(
            options => (options.Events, options.Eras) = (events, eras),
            services: registry ? null : EventsCoreRig.WithoutRegistry);

        Assert.Equal(advertised ? Extension : "none", Extensions(await rig.CapabilitiesAsync()));
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC3] the extension sits beside the tools capability and declares its "
                        + "listChanged")]
    public async Task The_extension_sits_beside_tools()
    {
        using var rig = new EventsCoreRig();

        Assert.Equal(
            """{"tools":{"listChanged":true},"extensions":{"io.modelcontextprotocol/events":{"listChanged":true}}}""",
            await rig.CapabilitiesAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC3] a host with no tool still advertises the extension alone")]
    public async Task The_extension_stands_alone_without_tools()
    {
        using var rig = new EventsCoreRig(services: services => services.RemoveAll<IMcpToolRegistry>());
        rig.Services.GetRequiredService<McpBaseCatalogue>().Bind(new("none", "none", _ => new EmptyHost()));

        Assert.Equal(
            """{"extensions":{"io.modelcontextprotocol/events":{"listChanged":true}}}""",
            await rig.CapabilitiesAsync());
    }

    [Fact(DisplayName = "[UC-045] [APIL-108 AC3] the extension id and the specification version are the pinned ones")]
    public void The_extension_constants_are_pinned()
    {
        Assert.Equal("io.modelcontextprotocol/events", McpEventsExtension.Id);
        Assert.Equal("beta", McpEventsExtension.SpecVersion);
    }

    private sealed class EmptyHost : McpHost;
}
