using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-220 AC4: the plan holds its refusal before the wrapper is written, and the wrapper is written parameter by
// parameter; a refusal met while writing an earlier argument is still the one reported.
[Trait("Layer", "Unit")]
public sealed class RefusalOrderTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Ordered
        {
            public sealed record Thing(Guid Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed record Owner;

            public sealed record Patch(string Id, Owner Owner);

            public sealed record Mapped([property: McpConfiguredMap] ConfiguredFieldMap Fields, Owner Owner);

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView)/*named*/)]
                public Task<Outcome<Thing>> Read(/*parameters*/) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    [Theory(DisplayName = "[APIL-220] AC4 a refusal of an earlier argument comes before an unbindable one later")]
    [InlineData("[CurrentUser] string invalid, System.Uri address", "",
        "the [CurrentUser] parameter 'invalid' is string; MCP carries the caller as a Guid")]
    [InlineData("Patch patch", "AliasHints = new[] { \"id = the only spelling\" }",
        "AliasHints gives 'id' its own hint, but 'id' is the ONLY spelling")]
    [InlineData("Mapped body", "", "the marked container for parameter 'body', on member 'Fields'")]
    public void The_first_refusal_is_the_one_reported(string parameters, string named, string refusal)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Ordered",
            Source.Replace("/*named*/", named.Length == 0 ? "" : ", " + named, StringComparison.Ordinal)
                .Replace("/*parameters*/", parameters, StringComparison.Ordinal),
            McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());

        var reported = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(
            refusal, reported.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }
}
