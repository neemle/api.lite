using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-121 AC 7: tools/list of a fixture that uses only the four attributes there were before the rule keywords,
// [ApiParam] descriptions and parameters, pinned before the MCP generator read any rule.
[Trait("Layer", "Unit")]
public sealed class ValidationMcpToolsListGoldenTests
{
    private const string Fixture = """
        #nullable enable
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Listed
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Draft(
                [property: Required, MaxLength(10)] string Title,
                [property: Email] string? Mail,
                [property: MinLength(2)] string? Code,
                [property: ApiParam("how many")] int Count/*members*/);

            public sealed class Drafts
            {
                [McpTool("draft.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Put([ApiParam("which")] string id, Draft body) => null!;
            }

            [McpToolHost]
            public partial class ListedHost : McpHost;
        }
        """;

    // tools/list of the fixture, its body record given the further members.
    internal static string Listed(string members, BuildProperties properties) =>
        Listed(Fixture.Replace("/*members*/", members, StringComparison.Ordinal), "Listed.ListedHost", properties);

    internal static string Listed(string source, string host, BuildProperties properties)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Listed", source, GeneratorCompileHarness.PlatformReferences()),
            properties, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var catalogue = (IReadOnlyList<McpToolSpec>)GeneratorCompileHarness.EmitAndLoad(run).GetType(host)!
            .GetMethod("GeneratedCatalogue", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        return McpToolsListJson.Render(catalogue, new Dictionary<string, string>(StringComparer.Ordinal));
    }

    // Each golden is written over several lines and read as one.
    internal static string Line(string lines) => lines.ReplaceLineEndings("");

    internal static readonly string Head = Line(
        """
        {"tools":[{"name":"draft.put","description":"put","inputSchema":{"type":"object","properties":{
        "id":{"type":"string","description":"which"},
        """);

    internal static readonly string Tail = Line(
        """
        },"required":["id","title","count"]}}]}
        """);

    [Fact(DisplayName = "[UC-026] tools/list of the four attributes, [ApiParam] descriptions and a parameter, byte for "
                        + "byte")]
    public void The_list_is_pinned() =>
        Assert.Equal(
            Head
            + Line("""
                "title":{"type":"string"},"mail":{"type":"string"},"code":{"type":"string"},
                "count":{"type":"integer","description":"how many"}
                """)
            + Tail,
            Listed("", BuildProperties.None));
}
