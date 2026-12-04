// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, round 1.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerFullAttackTests
{
    private const string Id = "APILITE031";
    private const string Prefix = "Neemle.ApiLite.SeenMembers.v1:";
    private const string Controller =
        "Neemle.ApiLite.ApiControllerAttribute";
    private const string Tool =
        "Neemle.ApiLite.McpToolAttribute";

    private static readonly BuildProperties Roots = new(
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.JsonLiteRootAttributes"] =
                "Wire.RootAttribute",
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Duplicate_marker_names_do_not_disable_valid_manifest_checks(
        bool reverseReferences)
    {
        const string dependencySource = """
            namespace Neemle.ApiLite
            {
                public sealed class ApiControllerAttribute
                    : System.Attribute { }
                public sealed class McpToolAttribute
                    : System.Attribute { }
            }
            """;

        var dependency = GeneratorCompileHarness.Compile(
            "DuplicateMarkers",
            dependencySource,
            GeneratorCompileHarness.FrameworkReferences());

        Assert.DoesNotContain(dependency.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        const string source = """
            namespace Wire
            {
                public sealed class RootAttribute : System.Attribute { }

                [Root]
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }
            """;

        var originalReferences =
            GeneratorCompileHarness.PlatformReferences();

        var ordinary = GeneratorCompileHarness.Compile(
            "OrdinaryRuntime", source, originalReferences);

        Assert.NotNull(ordinary.GetTypeByMetadataName(Controller));
        Assert.NotNull(ordinary.GetTypeByMetadataName(Tool));

        MetadataReference[] references =
        [
            .. originalReferences,
            dependency.ToMetadataReference(),
        ];
        if (reverseReferences)
            Array.Reverse(references);

        var input = GeneratorCompileHarness.Compile(
            "AmbiguousMarkers", source, references);

        var outcome = PeerTestDoubles.Run(
            input,
            Roots,
            new PeerMember("Wire", "Body", "Extra"),
            PeerTestDoubles.DefaultHintName,
            new SeenMembersGenerator());

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        // These are ambiguous, not absent.
        Assert.Null(outcome.Output.GetTypeByMetadataName(Controller));
        Assert.Null(outcome.Output.GetTypeByMetadataName(Tool));
        Assert.Equal(2,
            outcome.Output.GetTypesByMetadataName(Controller).Length);
        Assert.Equal(2,
            outcome.Output.GetTypesByMetadataName(Tool).Length);

        var entry = Assert.Single(outcome.Output.Assembly.GetAttributes(),
            a => a.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments.Length == 2
                && Equals(a.ConstructorArguments[0].Value,
                    Prefix + "Wire.Body"));
        Assert.Equal("Id", entry.ConstructorArguments[1].Value);

        var diagnostics = PeerTestDoubles.Analyze(
            outcome.Output, new PeerAddedMemberAnalyzer());

        Assert.DoesNotContain(diagnostics, d => d.Id != Id);
        var report = Assert.Single(diagnostics);
        Assert.Contains("Wire.Body has public property Extra",
            report.GetMessage());
    }

    [Fact]
    public void Report_location_cost_does_not_multiply_types_by_all_trees()
    {
        const int typeCount = 1024;
        const int fillerTreeCount = 4096;

        var source = new StringBuilder("""
            namespace Wire {
            public sealed class RootAttribute : System.Attribute { }
            """);
        var peer = new StringBuilder("namespace Wire {");

        for (var i = 0; i < typeCount; i++)
        {
            source.Append("[Root] public partial class T")
                .Append(i)
                .Append(" { public int Id { get; set; } }\n");
            peer.Append("public partial class T")
                .Append(i)
                .Append(" { public int Extra { get; set; } }\n");
        }
        source.Append('}');
        peer.Append('}');

        var trees = new List<SyntaxTree>
        {
            GeneratorCompileHarness.Parse(
                source.ToString(), path: "Roots.cs"),
        };
        for (var i = 0; i < fillerTreeCount; i++)
        {
            trees.Add(GeneratorCompileHarness.Parse(
                "", path: $"Empty{i}.cs"));
        }

        var input = GeneratorCompileHarness.Compile(
            "LocationCost",
            trees,
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            Roots,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind symbols before measuring analyzer allocations.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        long before = GC.GetTotalAllocatedBytes(precise: true);
        var diagnostics = PeerTestDoubles.Analyze(
            outcome.Output, new PeerAddedMemberAnalyzer());
        long allocated =
            GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.DoesNotContain(diagnostics, d => d.Id != Id);
        Assert.Equal(typeCount, diagnostics.Length);

        const long budget = 160L * 1024 * 1024;
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for "
            + $"{typeCount} reports across "
            + $"{outcome.Output.SyntaxTrees.Count()} trees; "
            + $"budget is {budget:N0} bytes.");
    }
}
