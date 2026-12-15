using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class GateParityTests
{
    private static readonly HostShape Adapter = HostShape.LeaseVibe;
    private static readonly HostShape Second = HostShape.OrgProject;

    [Fact(DisplayName = "[APIL-185 G.4] the two hosts differ in every name the declarations carry and in nothing else")]
    public void The_hosts_differ_in_names_only()
    {
        var names = GateParity.Names(Second, Adapter);

        Assert.Equal(Adapter.Pairs().Count(), names.Count);
        Assert.All(names, name => Assert.NotEqual(name.From, name.To));
        Assert.Equal(
            HostSource.Rest(Adapter), GateParity.Renamed(HostSource.Rest(Second), Second, Adapter));
        Assert.Equal(HostSource.Mcp(Adapter), GateParity.Renamed(HostSource.Mcp(Second), Second, Adapter));
    }

    [Theory(DisplayName = "[APIL-185 G.4] the generated sources of the two hosts are the same text once the host's "
        + "own names are put back")]
    [InlineData("rest")]
    [InlineData("mcp")]
    public void The_generated_sources_differ_in_names_only(string surface)
    {
        var second = surface == "rest" ? GateBuilds.Rest(Second) : GateBuilds.Mcp(Second);
        var adapter = surface == "rest" ? GateBuilds.Rest(Adapter) : GateBuilds.Mcp(Adapter);

        var renamed = GateParity.Renamed(second, Adapter);

        Assert.Equal(adapter.Generated.Keys.Order(StringComparer.Ordinal), renamed.Keys.Order(StringComparer.Ordinal));
        foreach (var (file, text) in adapter.Generated)
            Assert.Equal([], GateParity.Differences(text, renamed[file]));
        Assert.NotEqual(adapter.Text, second.Text);
    }

    [Fact(DisplayName = "[APIL-185 G.4] a renamed text is not equal by accident: one changed declaration breaks it")]
    public void A_changed_declaration_breaks_the_parity()
    {
        var source = HostSource.Rest(Second).Replace("Parent = \"orgId\"", "Parent = \"\"", StringComparison.Ordinal);

        Assert.NotEqual(HostSource.Rest(Adapter), GateParity.Renamed(source, Second, Adapter));
    }
}
