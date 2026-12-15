using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class DiscoverGoldenTests
{
    private const string Golden =
        """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","supportedVersions":["2026-07-28","2025-"""
        + """06-18"],"capabilities":{"tools":{"listChanged":true}},"ttlMs":60000,"cacheScope":"public","_meta":{"io."""
        + """modelcontextprotocol/serverInfo":{"name":"pin-server","version":"1.2.3"}}}}""";

    private static ApiLiteMcpHostRegistration Fixture => DiscoveryFixtureHost.Registration(DiscoveryFixtureHost.Three);

    [Fact(DisplayName = "[UC-040] [APIL-93 AC1] server/discover answers exactly the golden result for the fixture "
                        + "host")]
    public async Task Discover_answers_the_golden_result()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var reply = await rig.ModernAsync(DiscoveryRig.Discover);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Golden, reply.Body);
    }

    [Fact(DisplayName = "[UC-040] [APIL-93 AC1] instructions are carried only when McpInstructions is set")]
    public async Task Instructions_are_present_only_when_set()
    {
        await using var rig = await DiscoveryRig.StartAsync(
            Fixture, options: options => options.McpInstructions = "Read \"first\", then write.");

        var reply = await rig.ModernAsync(DiscoveryRig.Discover);

        GoldenJson.AssertByteExact(
            Golden.Replace(
                "\"ttlMs\"", "\"instructions\":\"Read \\u0022first\\u0022, then write.\",\"ttlMs\"",
                StringComparison.Ordinal),
            reply.Body);
    }

    [Fact(DisplayName = "[UC-040] [APIL-93 AC1] supportedVersions lists only the enabled eras: a modern-only host "
                        + "names the modern revision alone")]
    public async Task Supported_versions_follow_the_enabled_eras()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture, McpEras.Modern);

        var reply = await rig.ModernAsync(DiscoveryRig.Discover);

        GoldenJson.AssertByteExact(
            Golden.Replace(",\"2025-06-18\"", "", StringComparison.Ordinal), reply.Body);
    }

    [Fact(DisplayName = "[SEC][UC-040] [APIL-93 AC7] the discover result names no tool, no schema and no event type")]
    public async Task Discover_names_no_tool_schema_or_event()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var body = (await rig.ModernAsync(DiscoveryRig.Discover)).Body;

        GoldenJson.AssertByteExact(Golden, body);
        string[] forbidden =
        [
            DiscoveryFixtureHost.Zeta, DiscoveryFixtureHost.Upper, DiscoveryFixtureHost.Lower,
            "inputSchema", "outputSchema", "properties", "events",
        ];
        foreach (var word in forbidden)
            Assert.DoesNotContain(word, Golden, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-040] [APIL-93] the request id is echoed, a string id included")]
    public async Task The_request_id_is_echoed()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var reply = await rig.SendAsync(
            """{"jsonrpc":"2.0","id":"disco-7","method":"server/discover"}""", DiscoveryRig.Discover);

        GoldenJson.AssertByteExact(
            Golden.Replace("\"id\":1,", "\"id\":\"disco-7\",", StringComparison.Ordinal), reply.Body);
    }

    [Fact(DisplayName = "[UC-040] [APIL-93] a discover notification is accepted 202 with no body")]
    public async Task A_notification_has_no_answer()
    {
        await using var rig = await DiscoveryRig.StartAsync(Fixture);

        var reply = await rig.SendAsync("""{"jsonrpc":"2.0","method":"server/discover"}""", DiscoveryRig.Discover);

        Assert.Equal((202, ""), reply);
    }
}
