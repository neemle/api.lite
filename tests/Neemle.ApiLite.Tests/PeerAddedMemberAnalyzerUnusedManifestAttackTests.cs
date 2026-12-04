// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 4, round 1.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerUnusedManifestAttackTests
{
    [Fact]
    public void Unused_manifest_keys_do_not_copy_their_shared_member_payload()
    {
        const string prefix = "Neemle.ApiLite.SeenMembers.v1:";
        const int unusedKeyCount = 2048;
        const int tokenLength = 65_536;
        const long budget = 128L * 1024 * 1024;

        var source = new StringBuilder("""
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:#ignore", "")]

            """);

        for (var i = 0; i < unusedKeyCount; i++)
        {
            source.Append("[assembly: System.Reflection.AssemblyMetadata(\"")
                .Append(prefix)
                .Append("Wire.Absent")
                .Append(i)
                .AppendLine("\", Wire.Shared.Value)]");
        }

        source.Append("""
            namespace Wire
            {
                public static class Shared
                {
                    public const string Value =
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
            }
            """);

        var input = GeneratorCompileHarness.Compile(
            "UnusedManifestPayloadAttack",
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

        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        // Resolve every attack value before measuring analyzer allocations.
        var unusedEntries = outcome.Output.Assembly.GetAttributes()
            .Where(attribute =>
                attribute.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && attribute.ConstructorArguments.Length == 2
                && attribute.ConstructorArguments[0].Value is string key
                && key.StartsWith(
                    prefix + "Wire.Absent", StringComparison.Ordinal))
            .ToArray();

        Assert.Equal(unusedKeyCount, unusedEntries.Length);
        Assert.All(unusedEntries, attribute =>
            Assert.Equal(tokenLength,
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

        // Current Names allocates one token string per unused key:
        // 2048 * 65536 * 2 = 268,435,456 bytes of characters alone.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for unused keys "
            + $"sharing one payload; budget is {budget:N0} bytes.");
    }
}
