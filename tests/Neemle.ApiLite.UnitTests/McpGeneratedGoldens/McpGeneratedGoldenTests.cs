using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-216 (APIL-144 E1b): the whole generated MCP wrapper source and the published tool schemas of one fixture host,
// byte for byte, so an extraction out of McpToolGenerator that changes what is generated shows the line it changed.
[Trait("Layer", "Unit")]
public sealed class McpGeneratedGoldenTests
{
    private static readonly Lazy<GeneratorCompileHarness.Outcome> Generated = new(Generate);

    [Fact(DisplayName = "[APIL-216] AC2 the generated MCP wrapper source of the fixture is the golden bytes")]
    public void The_generated_wrapper_source_is_the_golden_bytes() =>
        McpGoldenFile.Match("McpTools.g.cs.golden", Generated.Value.Text("ApiLite.McpTools.g.cs"));

    [Fact(DisplayName = "[APIL-216] AC2 the published tool schemas of the fixture are the golden bytes")]
    public void The_published_tool_schemas_are_the_golden_bytes()
    {
        var host = GeneratorCompileHarness.EmitAndLoad(Generated.Value).GetType(McpGoldenSource.Host)!;
        var catalogue = (IReadOnlyList<McpToolSpec>)Read(host, "GeneratedCatalogue");
        var outputs = (IReadOnlyDictionary<string, string>)Read(host, "GeneratedOutputSchemas");

        McpGoldenFile.Match(
            "tools-list.json.golden", McpGoldenFile.Lined(McpToolsListJson.Render(catalogue, outputs)));
    }

    [Theory(DisplayName = "[APIL-216] AC2 a mismatch names the first differing line")]
    [InlineData("a\nb\nc", "a\nB\nc", "first differing line: 2\n  golden:    \"b\"\n  generated: \"B\"")]
    [InlineData("a\nb", "a\nb\nc", "first differing line: 3\n  golden:    (no such line)\n  generated: \"c\"")]
    [InlineData("a\n", "a", "first differing line: 2\n  golden:    \"\"\n  generated: (no such line)")]
    [InlineData("a\nb", "a\nb", null)]
    public void A_mismatch_names_the_first_differing_line(string golden, string generated, string? report) =>
        Assert.Equal(report, McpGoldenFile.FirstDifference(golden, generated));

    private static object Read(Type host, string member) =>
        host.GetMethod(member, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;

    private static GeneratorCompileHarness.Outcome Generate()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpGolden", McpGoldenSource.Text, McpGoldenReferences.All(), uniqueName: false);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // The REST generator reports a model, gate or audit declaration that is dropped, which would leave its question
        // out of the pinned wrappers without a word, and an [ApiParam] no surface reads: the fixture is a host that
        // builds with it.
        var rest = GeneratorCompileHarness.Run(compilation, new ApiGenerator());
        Assert.Empty(rest.Diagnostics.Select(d => d.ToString()));

        var run = GeneratorCompileHarness.Run(
            compilation, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        Assert.Empty(run.Diagnostics.Select(d => d.ToString()));
        return run;
    }
}
