// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 3, round 2.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerAssemblyAttributeAttackTests
{
    [Fact]
    public void Repeated_unrelated_assembly_attributes_do_not_rebuild_metadata_names()
    {
        const int depth = 128;
        const int attributeCount = 2048;
        const long budget = 128L * 1024 * 1024;

        var deep = string.Join(".",
            Enumerable.Repeat("Layer", depth));

        // An alias keeps the source small while each resolved attribute
        // class still has all 128 namespace segments.
        var source = new StringBuilder("using Noise = global::")
            .Append(deep)
            .AppendLine(".NoiseAttribute;")
            .AppendLine("""
                [assembly: System.Reflection.AssemblyMetadata(
                    "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]
                [assembly: System.Reflection.AssemblyMetadata(
                    "Neemle.ApiLite.SeenMembers.v1:#ignore", "")]
                """);

        for (var i = 0; i < attributeCount; i++)
            source.AppendLine("[assembly: Noise]");

        source.Append("namespace ").Append(deep).AppendLine("""
            {
                [System.AttributeUsage(
                    System.AttributeTargets.Assembly,
                    AllowMultiple = true)]
                public sealed class NoiseAttribute : System.Attribute { }
            }
            """);

        source.AppendLine("""
            namespace Wire
            {
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }
            """);

        var input = GeneratorCompileHarness.Compile(
            "AssemblyAttributeMetadataAttack",
            source.ToString(),
            GeneratorCompileHarness.PlatformReferences());

        var outcome = PeerTestDoubles.Run(
            input,
            BuildProperties.None,
            new PeerMember("Wire", "Body", "Extra"));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attributes before measurement.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        Assert.Equal(attributeCount,
            outcome.Output.Assembly.GetAttributes().Count(
                attribute =>
                    attribute.AttributeClass?.Name == "NoiseAttribute"));

        long before = GC.GetTotalAllocatedBytes(precise: true);

        var diagnostics = PeerTestDoubles.Analyze(
            outcome.Output, new PeerAddedMemberAnalyzer());

        long allocated =
            GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.DoesNotContain(diagnostics,
            diagnostic => diagnostic.Id != "APILITE031");

        var report = Assert.Single(diagnostics);
        Assert.Contains(
            "Wire.Body has public property Extra that",
            report.GetMessage());

        // Manifest.Entry calls BodyGraph.MetadataName separately for
        // every occurrence. Namespace concatenations alone allocate
        // at least 2 * 6 * (1 + ... + 128) * 2048
        // = 202,899,456 bytes, excluding headers and the leaf name.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for "
            + $"{attributeCount} occurrences of one unrelated assembly "
            + $"attribute; budget is {budget:N0} bytes.");
    }
}
