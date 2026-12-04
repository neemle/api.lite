// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 3, round 1.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerDuplicateMemberAttackTests
{
    [Fact]
    public void Duplicate_member_tokens_do_not_allocate_one_string_per_copy()
    {
        const string prefix = "Neemle.ApiLite.SeenMembers.v1:";
        const int exponent = 22;
        const long budget = 128L * 1024 * 1024;

        // A small source expression supplies 4,194,304 identical names.
        // Bind its constant value before measuring analyzer allocations.
        var source = new StringBuilder("""
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:Wire.Body",
                Wire.Tokens.Level22)]
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:#ignore", "")]

            namespace Wire
            {
                public partial class Body
                {
                    public int Id { get; set; }
                }

                public static class Tokens
                {
                    public const string Level0 = "Id,";

            """);

        for (var level = 1; level <= exponent; level++)
        {
            source.Append("public const string Level")
                .Append(level)
                .Append(" = Level")
                .Append(level - 1)
                .Append(" + Level")
                .Append(level - 1)
                .AppendLine(";");
        }

        source.AppendLine("} }");

        var input = GeneratorCompileHarness.Compile(
            "DuplicateMemberTokens",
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

        var entry = Assert.Single(outcome.Output.Assembly.GetAttributes(),
            attribute =>
                attribute.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && attribute.ConstructorArguments.Length == 2
                && Equals(attribute.ConstructorArguments[0].Value,
                    prefix + "Wire.Body"));

        var value = Assert.IsType<string>(
            entry.ConstructorArguments[1].Value);

        Assert.Equal(3 * (1 << exponent), value.Length);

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

        // Split creates millions of separate two-character strings.
        // Their storage plus array references exceeds 160 MiB,
        // despite the final member set containing only "Id".
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes for a manifest "
            + $"with one distinct member; budget is {budget:N0} bytes.");
    }
}
