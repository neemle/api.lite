using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: the wrapper words the refusal of an optional Guid from the plan's nullable mark, which holds where nullable
// annotations are off too.
[Trait("Layer", "Unit")]
public sealed class ObliviousMalformedTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Oblivious
        {
            public sealed record Thing(Guid Id);

            public static class ThingView
            {
                public static string Render(Thing thing) => "";
            }

            public sealed class ThingController
            {
        #nullable disable
                [McpTool("thing.read", Description = "d", Mask = "m", View = typeof(ThingView),
                    Malformed = new[] { "id = not an id" })]
                public Task<Outcome<Thing>> Read(Guid? id) => throw new NotImplementedException();
        #nullable restore
            }

            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    [Fact(DisplayName = "[APIL-221] AC1 an optional Guid with annotations off is read with its Malformed wording")]
    public void The_declared_wording_is_kept()
    {
        var compilation = GeneratorCompileHarness.Compile("Oblivious", Source, McpGoldenReferences.All());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());

        Assert.Empty(run.Diagnostics);
        var wrapper = GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs"));
        Assert.Contains(".TryGuid(", wrapper);
        Assert.Contains("\"not an id\"", wrapper);
    }
}
