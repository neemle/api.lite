// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass, round 1.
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
public sealed class PeerAddedMemberAnalyzerResourceAttackTests
{
    private const string Prefix = "Neemle.ApiLite.SeenMembers.v1:";
    private const long Budget = 128L * 1024 * 1024;

    [Fact]
    public void Unlisted_types_do_not_allocate_metadata_names_quadratically()
    {
        const int depth = 128;
        const int typeCount = 2048;

        var source = new StringBuilder($$"""
            [assembly: System.Reflection.AssemblyMetadata(
                "{{Prefix}}Wire.Body", "Id")]
            [assembly: System.Reflection.AssemblyMetadata(
                "{{Prefix}}#ignore", "")]

            namespace Wire
            {
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }

            """);

        source.Append("namespace ")
            .Append(string.Join(".", Enumerable.Repeat("Layer", depth)))
            .Append(" {");

        for (var i = 0; i < typeCount; i++)
            source.Append("public class T").Append(i).Append(" { }\n");

        source.Append('}');

        var input = GeneratorCompileHarness.Compile(
            "UnlistedTypeMetadataCost",
            source.ToString(),
            GeneratorCompileHarness.PlatformReferences());

        var outcome = PeerTestDoubles.Run(
            input,
            BuildProperties.None,
            new PeerMember("Wire", "Body", "Extra"));

        AssertBudget(outcome, "Extra");

        // For each unlisted type, MetadataName allocates intermediate
        // strings with at least 6*k characters, k = 1..128.
        // Payload alone: 2 * 6 * 8256 * 2048 = 202,899,456 bytes.
    }

    [Fact]
    public void Distinct_ignore_names_do_not_multiply_attribute_name_allocations()
    {
        const int ignoreCount = 8192;
        const int propertyCount = 512;

        var ignoreNames = string.Join(";",
            Enumerable.Range(0, ignoreCount)
                .Select(i => "Wire.Unused" + i + "Attribute"));

        var properties = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.JsonLiteRootAttributes"] =
                    "Wire.RootAttribute",
                ["build_property.JsonLiteIgnoreAttributes"] = ignoreNames,
            });

        const string source = """
            namespace Wire
            {
                public sealed class RootAttribute : System.Attribute { }
                public sealed class NoiseAttribute : System.Attribute { }

                [Root]
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }
            """;

        var peer = new StringBuilder(
            "namespace Wire { public partial class Body {");

        for (var i = 0; i < propertyCount; i++)
        {
            peer.Append("[Wire.Noise] public int Peer")
                .Append(i)
                .Append(" { get; set; }\n");
        }

        peer.Append("} }");

        var input = GeneratorCompileHarness.Compile(
            "DistinctIgnoreMetadataCost",
            source,
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            properties,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        AssertBudget(outcome, "Peer511");

        // All configured names are distinct and none matches Noise.
        // 8192 * 512 constructions of "Wire.NoiseAttribute":
        // character payload alone exceeds 152 MiB.
        // This is a SeenMembers defect, outside APIL-52's write surface.
    }

    private static void AssertBudget(
        GeneratorCompileHarness.Outcome outcome,
        string expectedMember)
    {
        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attributes before accounting.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        long before = GC.GetTotalAllocatedBytes(precise: true);

        var diagnostics = PeerTestDoubles.Analyze(
            outcome.Output, new PeerAddedMemberAnalyzer());

        long allocated =
            GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.DoesNotContain(diagnostics,
            diagnostic => diagnostic.Id != "APILITE031");

        var report = Assert.Single(diagnostics);
        Assert.Contains(expectedMember, report.GetMessage());

        Assert.True(allocated < Budget,
            $"Analyzer allocated {allocated:N0} bytes; "
            + $"budget is {Budget:N0} bytes.");
    }
}
