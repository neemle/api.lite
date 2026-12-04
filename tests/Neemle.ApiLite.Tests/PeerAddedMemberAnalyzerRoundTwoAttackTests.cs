// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, round 2.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerRoundTwoAttackTests
{
    [Fact]
    public void Duplicate_ignore_tokens_do_not_multiply_attribute_name_allocations()
    {
        const string prefix = "Neemle.ApiLite.SeenMembers.v1:";
        const int propertyCount = 512;
        const int repeatCount = 16_384;

        var ignore = string.Join(",",
            Enumerable.Repeat("Wire.UnusedIgnoreAttribute", repeatCount));

        var source = $$"""
            [assembly: System.Reflection.AssemblyMetadata(
                "{{prefix}}Wire.Body", "Id")]
            [assembly: System.Reflection.AssemblyMetadata(
                "{{prefix}}#ignore", "{{ignore}}")]

            namespace Wire
            {
                public sealed class NoiseAttribute : System.Attribute { }
                public sealed class UnusedIgnoreAttribute
                    : System.Attribute { }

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
            "DuplicateIgnoreTokenAttack",
            source,
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            BuildProperties.None,
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attributes before allocation accounting.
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
        Assert.Contains("Peer0", report.GetMessage());
        Assert.Contains("Peer511", report.GetMessage());

        const long budget = 128L * 1024 * 1024;
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for "
            + $"{propertyCount} peer properties and "
            + $"{repeatCount} repetitions of one ignore name; "
            + $"budget is {budget:N0} bytes.");
    }
}
