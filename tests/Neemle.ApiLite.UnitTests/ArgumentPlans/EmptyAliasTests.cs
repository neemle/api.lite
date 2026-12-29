using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-220: an Arguments entry that names no spelling left the slot with no argument name, and the generator threw
// while it wrote the read, so no wrapper of the host was generated and nothing said which declaration did it.
[Trait("Layer", "Unit")]
public sealed class EmptyAliasTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Aliasless
        {
            public sealed record Thing(Guid Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed record Patch(IReadOnlyList<string> Tags);

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView),
                    Arguments = new[] { "/*entry*/" })]
                public Task<Outcome<Thing>> Read(/*parameters*/) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    [Theory(DisplayName = "[APIL-220] an Arguments entry that names no alias is refused by name, and the generator "
        + "does not throw")]
    [InlineData("Guid id", "id =", "id")]
    [InlineData("string? name", "name = | ", "name")]
    [InlineData("Patch patch", "patch.Tags =", "patch.Tags")]
    public void An_entry_without_an_alias_is_refused(string parameters, string entry, string slot)
    {
        var run = Run(parameters, entry);

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        var refused = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE007", refused.Id);
        Assert.EndsWith(
            $"Arguments entry '{entry}' names no alias, so '{slot}' would be read from no argument: write "
            + "'<parameter> = <alias> | <alias>'",
            refused.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    private static GeneratorCompileHarness.Outcome Run(string parameters, string entry)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Aliasless",
            Source.Replace("/*entry*/", entry, StringComparison.Ordinal)
                .Replace("/*parameters*/", parameters, StringComparison.Ordinal),
            McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
    }
}
