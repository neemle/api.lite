using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class GateSuiteTests
{
    public static TheoryData<string, string, string> Gate()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var assertion in GateAssertions.All.Keys)
            foreach (var host in new[] { "lv", "org" })
                foreach (var surface in new[] { "rest", "mcp" })
                    data.Add(assertion, host, surface);
        return data;
    }

    public static TheoryData<string, string> Keyed()
    {
        var data = new TheoryData<string, string>();
        foreach (var assertion in KeyedAssertions.All.Keys)
            foreach (var surface in new[] { "rest", "mcp" })
                data.Add(assertion, surface);
        return data;
    }

    [Theory(DisplayName = "[APIL-185 AC4] the same gate assertion holds on the LeaseVibe-shaped host and on the "
        + "org/project host, on REST and on MCP")]
    [MemberData(nameof(Gate))]
    public void The_gate_assertion_holds(string assertion, string host, string surface) =>
        GateAssertions.All[assertion](GateRigs.Create(host, surface));

    [Theory(DisplayName = "[APIL-185 AC4] a model with a string id holds the gate assertions on REST and on MCP")]
    [MemberData(nameof(Keyed))]
    public void The_string_id_assertion_holds(string assertion, string surface) =>
        KeyedAssertions.All[assertion](GateRigs.Create("org", surface, "keyed"));

    [Fact(DisplayName = "[APIL-185 AC4] the catalogue is not vacuous: it names the seven assertions the adapter suite "
        + "makes and runs on four hosts")]
    public void The_catalogue_covers_the_adapter_suite()
    {
        var names = string.Join("|", GateAssertions.All.Keys);

        foreach (var word in new[] { "Reach", "gate", "parent", "permission", "audit", "stage", "anonymous" })
            Assert.Contains(word, names, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(GateAssertions.All.Count * 4, Gate().Count());
    }
}
