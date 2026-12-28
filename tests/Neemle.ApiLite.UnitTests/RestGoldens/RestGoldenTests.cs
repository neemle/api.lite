using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-215 (APIL-144 D2): today's REST endpoints and OpenAPI document, whole, before the generators' readers and
// writers are extracted. A change of one byte fails here.
[Trait("Layer", "Unit")]
public sealed class RestGoldenTests
{
    [Fact(DisplayName = "[APIL-215] the whole generated endpoint source of the fixture is byte-identical to its golden")]
    public void The_endpoint_source_is_pinned() =>
        GoldenFile.Matches("Endpoints.golden", RestGoldenFixture.Output.Endpoints);

    [Fact(DisplayName = "[APIL-215] the whole OpenAPI document of the fixture is byte-identical to its golden")]
    public void The_openapi_document_is_pinned() =>
        GoldenFile.Matches("OpenApi.golden", RestGoldenFixture.Output.OpenApi);

    [Fact(DisplayName = "[APIL-215] the fixture has no generator error and its generated source compiles")]
    public void The_fixture_builds()
    {
        var run = RestGoldenFixture.Output.Run;

        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        GeneratorCompileHarness.EmitAndLoad(run);
    }

    [Theory(DisplayName = "[APIL-215] a mismatch names the first differing line and column and shows both sides")]
    [InlineData("a\nbcd\ne", "a\nbXd\ne", "line 2, column 2\ngolden: |bcd|\nactual: |bXd|")]
    [InlineData("a", "a\nb", "line 2, column 1\ngolden: (no such line)\nactual: |b|")]
    [InlineData("a\nb", "a", "line 2, column 1\ngolden: |b|\nactual: (no such line)")]
    [InlineData("a\n", "a", "line 2, column 1\ngolden: ||\nactual: (no such line)")]
    [InlineData("a\r\nb", "a\nb", "line 1, column 2\ngolden: |a\\r|\nactual: |a|")]
    public void A_mismatch_names_the_first_differing_line(string golden, string actual, string told) =>
        Assert.Equal("first difference at " + told, Difference(golden, actual));

    [Fact(DisplayName = "[APIL-215] a difference deep in a long line is shown with the text around it only")]
    public void A_long_line_is_excerpted()
    {
        var head = new string('x', 500);

        var told = Difference(head + "1" + head, head + "2" + head);

        var side = new string('x', 60);
        var tail = new string('x', 99);
        Assert.Equal(
            "first difference at line 1, column 501\ngolden: |" + side + "1" + tail + "|\nactual: |" + side + "2"
            + tail + "|",
            told);
    }

    [Fact(DisplayName = "[APIL-215] equal bytes are no difference, and a byte order mark is one")]
    public void Only_equal_bytes_match()
    {
        Assert.Null(Difference("a\nb\n", "a\nb\n"));
        Assert.NotNull(GoldenFile.Difference([0xEF, 0xBB, 0xBF, (byte)'a'], [(byte)'a']));
    }

    private static string? Difference(string golden, string actual) =>
        GoldenFile.Difference(Encoding.UTF8.GetBytes(golden), Encoding.UTF8.GetBytes(actual));
}
