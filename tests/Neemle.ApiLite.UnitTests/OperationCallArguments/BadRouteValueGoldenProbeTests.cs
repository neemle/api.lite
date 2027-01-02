using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class BadRouteValueGoldenProbeTests
{
    [Fact]
    public void The_golden_with_two_blocks_moved_is_the_generated_source()
    {
        var path = Path.Combine(
            LibraryTree.Root, "tests", "Neemle.ApiLite.UnitTests", "RestGoldens", "Endpoints.golden");
        var lines = File.ReadAllText(path).Split('\n').ToList();

        Move(lines, "app.MapDelete(\"/plain/notes/{number}\"", "var number = __rv_number.Value;");
        Move(lines, "app.MapPost(\"/api/golden/skipped/{tenantId}\"", "var tenantId = __rv_tenantId.Value;");

        Assert.Equal(string.Join("\n", lines), RestGoldenFixture.Output.Endpoints);
    }

    private static void Move(List<string> lines, string action, string last)
    {
        var start = lines.FindIndex(x => x.Contains(action, StringComparison.Ordinal));
        var admit = lines.FindIndex(start, x => x.Contains("AdmitAsync(ctx)", StringComparison.Ordinal));
        var first = lines.FindIndex(start, x => x.Contains("IsPadded(ctx.Request.RouteValues", StringComparison.Ordinal));
        var end = lines.FindIndex(first, x => x.Contains(last, StringComparison.Ordinal));
        var block = lines.GetRange(first, end - first + 1);
        lines.RemoveRange(first, block.Count);
        lines.InsertRange(admit, block);
    }
}
