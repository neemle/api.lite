using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: the wording of a Malformed entry is for the optional Guid value. A class of the host's own named
// System.Guid is none, and the entry is refused as one no binding can return.
[Trait("Layer", "Unit")]
public sealed class ShadowedGuidTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace System
        {
            public sealed class Guid { }
        }

        namespace Shadowed
        {
            public sealed record Thing(string Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed class ThingController
            {
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView),
                    Malformed = new[] { "id = not an id" })]
                public Task<Outcome<Thing>> Read(System.Guid? id) => throw new NotImplementedException();
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    [Fact(DisplayName = "[APIL-221] a class named System.Guid is no optional Guid for a Malformed entry")]
    public void A_shadowing_class_takes_no_wording()
    {
        var compilation = GeneratorCompileHarness.Compile("Shadowed", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());

        var refused = Assert.Single(run.Diagnostics);
        Assert.Contains(
            "Malformed declares a refusal literal for 'id'",
            refused.GetMessage(System.Globalization.CultureInfo.InvariantCulture));
    }
}
