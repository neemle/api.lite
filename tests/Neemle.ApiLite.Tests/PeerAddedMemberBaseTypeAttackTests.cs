using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// A peer that gives a body type a base type (a partial declaration with a base list, legal when no other part names
// one) adds the base's properties to the wire shape of the body without adding an own property name.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberBaseTypeAttackTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public partial class Body
            {
                public string? Name { get; set; }
                public Inner Nested { get; set; } = new();
            }

            public partial class Inner { public int Z { get; set; } }
        }
        """;

    [Fact(DisplayName = "a peer that gives a body a source base type adds the base's properties: reported")]
    public void A_peer_added_base_type_is_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Analyzed", Source, GeneratorCompileHarness.PlatformReferences());
        var peer = new PeerTestDoubles.TextGenerator("namespace Wire { public partial class Body : Inner { } }");
        var outcome = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None, new SeenMembersGenerator(), peer);
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal("Name,Nested", PeerAddedMemberAnalyzerTests.Seen(outcome.Output, "Wire.Body"));
        Assert.Equal("Z", PeerAddedMemberAnalyzerTests.Seen(outcome.Output, "Wire.Inner"));
        Assert.Equal("Inner", outcome.Output.GetTypeByMetadataName("Wire.Body")!.BaseType!.Name);
        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(outcome.Output));
        Assert.Contains("Z", report.GetMessage());
    }
}
