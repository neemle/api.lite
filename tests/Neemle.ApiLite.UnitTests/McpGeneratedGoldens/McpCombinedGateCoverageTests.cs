// APIL-216, attack review, FULL pass, round 1: placed as the reviewer wrote it.
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpCombinedGateCoverageTests
{
    [Fact]
    public void Golden_fixture_combines_a_custom_gate_and_permission()
    {
        Assert.Matches(
            new Regex(
                @"\[Owner\]\s*\[RequirePermission\(""items\.write""\)\]",
                RegexOptions.CultureInvariant),
            McpGoldenSource.Text);
    }
}
