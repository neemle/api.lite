using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221 AC6: Required on a nullable number overrides the plan: the catalogue publishes it required and the wrapper
// refuses a blank value of it.
[Trait("Layer", "Unit")]
public sealed class RequiredOverrideTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Override
        {
            public sealed record Thing(Guid Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView),
                    Required = new[] { "count" })]
                public Task<Outcome<Thing>> Read(int? count) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    [Fact(DisplayName = "[APIL-221] AC6 a nullable number declared Required is published required and refused blank")]
    public void Required_overrides_the_plan()
    {
        var compilation = GeneratorCompileHarness.Compile("Override", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());

        Assert.Empty(run.Diagnostics);
        var wrapper = GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs"));
        Assert.Contains("new(\"count\", \"integer\", true", wrapper);
        Assert.Contains("OnlyEmpty(__a, \"count\")", wrapper);
    }
}
