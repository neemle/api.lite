// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-52, pass FULL, fresh pass 5, round 1.
using System;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("APILITE031 full attacks")]
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberAnalyzerFifthAttackTests
{
    [Fact]
    public void Matching_attribute_names_do_not_copy_namespace_prefixes_per_property()
    {
        const int depth = 128;
        const int propertyCount = 2048;
        const long budget = 128L * 1024 * 1024;

        var deep = string.Join(".",
            Enumerable.Repeat("Layer", depth));

        var source = $$"""
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:#ignore",
                "{{deep}}.HideAttribute")]

            namespace Wire
            {
                public enum Cond { Never = 0, Always = 7 }

                public partial class Body
                {
                    public int Id { get; set; }
                }
            }

            namespace {{deep}}
            {
                public sealed class HideAttribute : System.Attribute
                {
                    public HideAttribute(Wire.Cond condition) { }
                }
            }
            """;

        var peer = new StringBuilder("using Hidden = global::")
            .Append(deep)
            .Append(".HideAttribute; namespace Wire { partial class Body {");

        for (var i = 0; i < propertyCount; i++)
        {
            peer.Append("[Hidden(Wire.Cond.Never)] public int Peer")
                .Append(i)
                .AppendLine(" { get; set; }");
        }
        peer.Append("} }");

        var input = GeneratorCompileHarness.Compile(
            "RepeatedMatchingAttributeNames",
            source,
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            BuildProperties.None,
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        // Bind compilation symbols and attributes before accounting.
        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        var body = outcome.Output.GetTypeByMetadataName("Wire.Body")!;
        var properties = body.GetMembers().OfType<IPropertySymbol>().ToArray();
        Assert.Equal(propertyCount + 1, properties.Length);

        foreach (var property in properties)
        {
            foreach (var attribute in property.GetAttributes())
            {
                _ = attribute.ConstructorArguments;
                _ = attribute.NamedArguments;
            }
        }

        long before = GC.GetTotalAllocatedBytes(precise: true);
        var diagnostics = PeerTestDoubles.Analyze(
            outcome.Output, new PeerAddedMemberAnalyzer());
        long allocated =
            GC.GetTotalAllocatedBytes(precise: true) - before;

        Assert.DoesNotContain(diagnostics,
            diagnostic => diagnostic.Id != "APILITE031");

        var report = Assert.Single(diagnostics);
        Assert.Contains("Peer0", report.GetMessage());
        Assert.Contains("Peer2047", report.GetMessage());

        // BodyGraph.MetadataName repeatedly prepends namespace segments.
        // Character storage alone exceeds:
        // 2 * 6 * (1 + ... + 128) * 2048 = 202,899,456 bytes.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes rebuilding one "
            + $"matching attribute name; budget is {budget:N0} bytes.");
    }

    [Fact]
    public void Repeated_condition_values_do_not_rescan_a_wide_enum()
    {
        const int enumFieldCount = 16_384;
        const int propertyCount = 512;
        const long budget = 128L * 1024 * 1024;

        var source = new StringBuilder("""
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]
            [assembly: System.Reflection.AssemblyMetadata(
                "Neemle.ApiLite.SeenMembers.v1:#ignore",
                "Wire.HideAttribute")]

            namespace Wire
            {
                public partial class Body
                {
                    public int Id { get; set; }
                }

                public enum Cond
                {
            """);

        // Distinct values above 1 avoid Roslyn's cached boxed 0 and 1.
        for (var i = 0; i < enumFieldCount; i++)
        {
            source.Append("F").Append(i)
                .Append(" = ").Append(i + 2).AppendLine(",");
        }

        source.Append("Never = ").Append(enumFieldCount + 2)
            .Append(", Always = ").Append(enumFieldCount + 3)
            .AppendLine("""
                }

                public sealed class HideAttribute : System.Attribute
                {
                    public HideAttribute(Cond condition) { }
                }
            }
            """);

        var peer = new StringBuilder(
            "namespace Wire { partial class Body {");

        for (var i = 0; i < propertyCount; i++)
        {
            peer.Append("[Wire.Hide(Wire.Cond.Never)] public int Peer")
                .Append(i)
                .AppendLine(" { get; set; }");
        }
        peer.Append("} }");

        var input = GeneratorCompileHarness.Compile(
            "RepeatedWideEnumCondition",
            source.ToString(),
            GeneratorCompileHarness.PlatformReferences());

        var outcome = GeneratorCompileHarness.Run(
            input,
            BuildProperties.None,
            new PeerTestDoubles.TextGenerator(peer.ToString()));

        Assert.All(outcome.Result.Results,
            result => Assert.Null(result.Exception));

        Assert.DoesNotContain(outcome.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);

        // Warm both enum constants and property attributes.
        var condition = outcome.Output.GetTypeByMetadataName("Wire.Cond")!;
        Assert.Equal(enumFieldCount + 2,
            condition.GetMembers().OfType<IFieldSymbol>()
                .Count(field => field.HasConstantValue));

        foreach (var field in condition.GetMembers().OfType<IFieldSymbol>())
            _ = field.ConstantValue;

        var body = outcome.Output.GetTypeByMetadataName("Wire.Body")!;
        foreach (var property in body.GetMembers().OfType<IPropertySymbol>())
        {
            foreach (var attribute in property.GetAttributes())
            {
                _ = attribute.ConstructorArguments;
                _ = attribute.NamedArguments;
            }
        }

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

        // Always repeats the same enum traversal per property.
        // 16,384 * 512 boxed Int32 values, at 24 bytes each,
        // account for 201,326,592 bytes before other allocations.
        Assert.True(allocated < budget,
            $"Analyzer allocated {allocated:N0} bytes resolving one "
            + $"repeated enum condition; budget is {budget:N0} bytes.");
    }
}
