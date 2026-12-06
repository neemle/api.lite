// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass, round 2.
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
public sealed class PeerAddedMemberAnalyzerEagerAttributeAttackTests
{
    [Fact]
    public void First_ignore_match_does_not_build_unrelated_attribute_names()
    {
        const string prefix = "Neemle.ApiLite.SeenMembers.v1:";
        const int depth = 128;
        const int propertyCount = 512;
        const int noiseCount = 4;
        const long budget = 128L * 1024 * 1024;

        var deep = string.Join(".",
            Enumerable.Repeat("Layer", depth));

        var source = new StringBuilder("""
            namespace Wire
            {
                public sealed class RootAttribute : System.Attribute { }

                [Root]
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }
            """);

        source.Append("\nnamespace ").Append(deep).Append(" {");
        for (var i = 0; i < noiseCount; i++)
        {
            source.Append("public sealed class Noise")
                .Append(i)
                .Append("Attribute : System.Attribute { }\n");
        }
        source.Append('}');

        // One alias keeps the attack input small. Metadata names still
        // contain all 128 namespace segments.
        var peer = new StringBuilder("using NoiseNs = global::")
            .Append(deep)
            .Append("; namespace Wire { public partial class Body {\n");

        for (var i = 0; i < propertyCount; i++)
        {
            // This is the first effective ignore name, and Always.
            peer.Append("[global::Neemle.JsonLite.JsonLiteIgnore]");

            for (var n = 0; n < noiseCount; n++)
                peer.Append("[NoiseNs.Noise").Append(n).Append(']');

            peer.Append("public int Ignored")
                .Append(i)
                .Append(" { get; set; }\n");
        }

        peer.Append("public int Extra { get; set; } } }");

        var properties = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.JsonLiteRootAttributes"] =
                    "Wire.RootAttribute",
            });

        var input = GeneratorCompileHarness.Compile(
            "EagerAttributeNameAttack",
            source.ToString(),
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            properties,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attributes before accounting.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var attributes = outcome.Output.Assembly.GetAttributes();
        var bodyEntry = Assert.Single(attributes,
            a => a.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments.Length == 2
                && Equals(a.ConstructorArguments[0].Value,
                    prefix + "Wire.Body"));
        Assert.Equal("Id", bodyEntry.ConstructorArguments[1].Value);

        var ignoreEntry = Assert.Single(attributes,
            a => a.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments.Length == 2
                && Equals(a.ConstructorArguments[0].Value,
                    prefix + "#ignore"));
        Assert.StartsWith(
            "Neemle.JsonLite.JsonLiteIgnoreAttribute,",
            Assert.IsType<string>(
                ignoreEntry.ConstructorArguments[1].Value));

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

        // Each unrelated metadata-name construction concatenates
        // namespace prefixes of at least 6*k characters, k=1..128.
        // Character storage alone:
        // 2 * 6 * 8256 * 512 * 4 = 202,899,456 bytes.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes after the first "
            + $"ignore name already decided all {propertyCount} "
            + $"ignored properties; budget is {budget:N0} bytes.");
    }
}
