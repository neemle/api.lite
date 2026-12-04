// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 4, round 2.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerMatchedManifestAttackTests
{
    [Fact]
    public void Matching_types_do_not_copy_the_same_member_payload_per_type()
    {
        const string prefix = "Neemle.ApiLite.SeenMembers.v1:";
        const int matchedTypeCount = 2048;
        const int tokenLength = 65_536;
        const long budget = 128L * 1024 * 1024;

        var source = new StringBuilder("""
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:#ignore", "")]
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]

            """);

        for (var i = 0; i < matchedTypeCount; i++)
        {
            source.Append("[assembly: System.Reflection.AssemblyMetadata(\"")
                .Append(prefix)
                .Append("Wire.T")
                .Append(i)
                .AppendLine("\", Wire.Shared.Value)]");
        }

        source.AppendLine("""
            namespace Wire
            {
                public static class Shared
                {
                    public const string Value = "Id," +
            """);
        source.Append('"')
            .Append('X', tokenLength)
            .AppendLine("\";");
        source.AppendLine("""
                }

                public partial class Body
                {
                    public int Id { get; set; }
                }
            """);

        for (var i = 0; i < matchedTypeCount; i++)
        {
            source.Append("public sealed class T")
                .Append(i)
                .AppendLine(" { public int Id { get; set; } }");
        }

        source.AppendLine("}");

        var input = GeneratorCompileHarness.Compile(
            "MatchedManifestPayloadAttack",
            source.ToString(),
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            BuildProperties.None,
            new PeerTestDoubles.TextGenerator("""
                namespace Wire
                {
                    partial class Body
                    {
                        public int Extra { get; set; }
                    }
                }
                """));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attribute constants before accounting.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        for (var i = 0; i < matchedTypeCount; i++)
        {
            Assert.NotNull(
                outcome.Output.GetTypeByMetadataName("Wire.T" + i));
        }

        var entries = outcome.Output.Assembly.GetAttributes()
            .Where(attribute =>
                attribute.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && attribute.ConstructorArguments.Length == 2
                && attribute.ConstructorArguments[0].Value is string key
                && key.StartsWith(prefix + "Wire.T",
                    StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(matchedTypeCount, entries.Length);
        Assert.All(entries, attribute =>
            Assert.Equal(tokenLength + 3,
                Assert.IsType<string>(
                    attribute.ConstructorArguments[1].Value).Length));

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

        // Every T key matches. Each independently copies the long token:
        // 2048 * 65536 * 2 = 268,435,456 character-storage bytes alone.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for matching types "
            + $"sharing one member payload; budget is {budget:N0} bytes.");
    }
}
