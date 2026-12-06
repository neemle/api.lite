// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 5, round 2.
using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerFifthRoundTwoAttackTests
{
    [Fact]
    public void Closed_generic_attributes_share_their_metadata_name_cache_entry()
    {
        const int depth = 128;
        const int count = 2048;
        const long budget = 128L * 1024 * 1024;

        var deep = string.Join(".", Enumerable.Repeat("Layer", depth));
        var source = Manifest(deep + ".HideAttribute`1")
            + "namespace " + deep + """
                {
                    public sealed class HideAttribute<T>
                        : System.Attribute { }
                }
                """;

        var peer = new StringBuilder("using HideNs = global::")
            .Append(deep)
            .AppendLine("; namespace Wire {");

        for (var i = 0; i < count; i++)
            peer.Append("public sealed class A").Append(i)
                .AppendLine(" { }");

        peer.AppendLine("partial class Body {");
        for (var i = 0; i < count; i++)
            peer.Append("[HideNs.Hide<A").Append(i)
                .Append(">] public int Ignored").Append(i)
                .AppendLine(" { get; set; }");

        peer.AppendLine("public int Extra { get; set; } } }");
        var output = Driven(source, peer.ToString());

        var classes = output.GetTypeByMetadataName("Wire.Body")!
            .GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => p.GetAttributes())
            .Select(a => a.AttributeClass!)
            .ToArray();

        // Different constructed symbols, exactly one metadata identity.
        Assert.Equal(count, classes.Distinct<INamedTypeSymbol>(
            SymbolEqualityComparer.Default).Count());
        Assert.Single(classes.Select(t => t.OriginalDefinition)
            .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default));

        long before = GC.GetTotalAllocatedBytes(precise: true);
        Check(output);
        long allocated = GC.GetTotalAllocatedBytes(precise: true) - before;

        // Each construction misses the current symbol-keyed cache.
        // Namespace character storage alone:
        // 2 * 6 * (1 + ... + 128) * 2048 = 202,899,456 bytes.
        Assert.True(allocated < budget,
            $"Allocated {allocated:N0} bytes for constructed attributes "
            + $"sharing one metadata name; budget {budget:N0}.");
    }

    [Fact]
    public void Long_enum_hash_collisions_do_not_make_one_condition_quadratic()
    {
        // Distinct boxed Int64 values with identical hash codes.
        for (long i = 2; i < 65_538; i++)
            Assert.Equal(0, (i * 0x100000001L).GetHashCode());

        var ordinary = EnumOutput(colliding: false);
        var hostile = EnumOutput(colliding: true);

        // Warm analyzer/JIT paths. Every analysis gets its own cache.
        Check(ordinary);
        double ordinarySeconds = double.PositiveInfinity;
        for (var sample = 0; sample < 3; sample++)
        {
            var timer = Stopwatch.StartNew();
            Check(ordinary);
            ordinarySeconds = Math.Min(
                ordinarySeconds, timer.Elapsed.TotalSeconds);
        }

        var attackTimer = Stopwatch.StartNew();
        Check(hostile);
        double attackSeconds = attackTimer.Elapsed.TotalSeconds;

        // Same field count and requested condition; only values differ.
        double budgetSeconds = 1 + 8 * ordinarySeconds;
        Assert.True(attackSeconds <= budgetSeconds,
            $"Colliding enum took {attackSeconds:F3}s; ordinary enum "
            + $"took {ordinarySeconds:F3}s; budget {budgetSeconds:F3}s.");
    }

    private static Compilation EnumOutput(bool colliding)
    {
        var source = new StringBuilder(Manifest("Wire.HideAttribute"))
            .AppendLine("""
                namespace Wire {
                    public enum Cond : long {
                        Never = 1,
                        Always = 0,
                """);

        for (var i = 0; i < 65_536; i++)
        {
            long value = colliding
                ? (i + 2L) * 0x100000001L
                : i + 2L;
            source.Append("F").Append(i).Append(" = ")
                .Append(value.ToString(CultureInfo.InvariantCulture))
                .AppendLine("L,");
        }

        source.AppendLine("""
                }
                public sealed class HideAttribute : System.Attribute {
                    public HideAttribute(Cond condition) { }
                }
                }
                """);

        return Driven(source.ToString(), """
            namespace Wire {
                partial class Body {
                    [Hide(Cond.Never)]
                    public int Extra { get; set; }
                }
            }
            """);
    }

    private static Compilation Driven(string source, string peer)
    {
        var input = GeneratorCompileHarness.Compile(
            "FifthRoundTwoCacheAttack", source,
            GeneratorCompileHarness.PlatformReferences());
        var outcome = GeneratorCompileHarness.Run(
            input, BuildProperties.None,
            new PeerTestDoubles.TextGenerator(peer));

        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            d => d.Severity == DiagnosticSeverity.Error);

        // Resolve compiler-owned symbols and constants before measuring.
        _ = outcome.Output.Assembly.GetAttributes();
        foreach (var property in outcome.Output
            .GetTypeByMetadataName("Wire.Body")!
            .GetMembers().OfType<IPropertySymbol>())
        {
            foreach (var attribute in property.GetAttributes())
            {
                _ = attribute.ConstructorArguments;
                _ = attribute.NamedArguments;
            }
        }

        if (outcome.Output.GetTypeByMetadataName("Wire.Cond") is { } condition)
            foreach (var field in condition.GetMembers().OfType<IFieldSymbol>())
                _ = field.ConstantValue;

        return outcome.Output;
    }

    private static string Manifest(string ignore) => $$"""
        [assembly: System.Reflection.AssemblyMetadata(
            "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]
        [assembly: System.Reflection.AssemblyMetadata(
            "Neemle.ApiLite.SeenMembers.v1:#ignore", "{{ignore}}")]
        namespace Wire {
            public partial class Body {
                public int Id { get; set; }
            }
        }
        """;

    private static void Check(Compilation output)
    {
        var diagnostics = PeerTestDoubles.Analyze(
            output, new PeerAddedMemberAnalyzer());

        Assert.DoesNotContain(diagnostics, d => d.Id != "APILITE031");
        var report = Assert.Single(diagnostics);
        Assert.Contains(
            "Wire.Body has public property Extra that",
            report.GetMessage());
    }
}
