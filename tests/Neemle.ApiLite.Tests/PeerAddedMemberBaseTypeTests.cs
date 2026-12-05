using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-52 (round 6): a base type a peer gives a manifest type adds the base's properties to its wire shape without an
// own property name, so the manifest records the base each type had (entries under SeenMembers.BasePrefix, apart from
// the member lists) and the analyzer reports a type whose final base is not the recorded one, naming the members of
// the part of the base chain the recorded chain did not hold. No base entry for a type, or a manifest stating one
// twice with two values, says nothing about its base.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberBaseTypeTests
{
    private static string Source(string types, string bodyBase = "", string manifest = "") => $$"""
        using System;
        using System.Reflection;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        {{manifest}}
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public partial class Body{{bodyBase}} { public string? Name { get; set; } }
            {{types}}
        }
        """;

    private static Compilation Peered(string source, string? peer)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AnalyzedBase", source, GeneratorCompileHarness.PlatformReferences());
        var generators = peer is null
            ? new IIncrementalGenerator[] { new SeenMembersGenerator() }
            : [new SeenMembersGenerator(), new PeerTestDoubles.TextGenerator(peer)];
        var outcome = GeneratorCompileHarness.Run(compilation, BuildProperties.None, generators);
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return outcome.Output;
    }

    private static string? Recorded(Compilation output, string type)
    {
        foreach (var attribute in output.Assembly.GetAttributes())
            if (attribute.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                && (string?)attribute.ConstructorArguments[0].Value == SeenMembers.BasePrefix + type)
                return (string?)attribute.ConstructorArguments[1].Value;
        return null;
    }

    private static string At(Diagnostic report) =>
        report.Location.SourceTree!.GetText().ToString(report.Location.SourceSpan);

    [Fact(DisplayName = "the manifest records the base each type had, empty for none, apart from the member lists")]
    public void The_base_of_each_manifest_type_is_recorded()
    {
        var output = Peered(
            Source("public partial class Inner { public int Z { get; set; } }", " : Inner"), null);

        Assert.Equal("Wire.Inner", Recorded(output, "Wire.Body"));
        Assert.Equal("", Recorded(output, "Wire.Inner"));
        Assert.Equal("Name", PeerAddedMemberAnalyzerTests.Seen(output, "Wire.Body"));
        Assert.Null(PeerAddedMemberAnalyzerTests.Seen(output, "Wire.Body#base"));
    }

    [Fact(DisplayName = "a base type the peer defines, which the manifest does not name, is reported with its members")]
    public void A_peer_defined_base_is_reported()
    {
        var output = Peered(
            Source(""),
            "namespace Wire { public partial class Body : PeerBase { } "
            + "public class PeerBase { public int Extra { get; set; } public int More { get; set; } } }");

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(output));
        Assert.Equal("Body", At(report));
        Assert.Contains("Extra, More", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a nested generic base is reported by its members")]
    public void A_nested_generic_base_is_reported()
    {
        var output = Peered(
            Source(""),
            "namespace Wire { public partial class Body : Holder.Box<int> { } "
            + "public static class Holder { public class Box<T> { public int Deep { get; set; } } } }");

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(output));
        Assert.Contains("Deep", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a base a peer gives to a base is reported at that base, and the type that inherits from it, "
                        + "whose own base is the one recorded, is not")]
    public void A_peer_added_base_of_a_base_is_reported_at_the_base()
    {
        var output = Peered(
            Source("public partial class Mid { public int M { get; set; } }", " : Mid"),
            "namespace Wire { public partial class Mid : Peered { } "
            + "public class Peered { public int P1 { get; set; } } }");

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(output));
        Assert.Equal("Mid", At(report));
        Assert.Contains("P1", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a base the source names and no peer touches is no report")]
    public void An_unchanged_base_is_silent()
    {
        var output = Peered(Source("public partial class Inner { public int Z { get; set; } }", " : Inner"), null);

        Assert.Empty(PeerAddedMemberAnalyzerTests.Reports(output));
    }

    [Fact(DisplayName = "a peer that adds a base and an own member is one report that names both")]
    public void A_base_and_an_own_member_are_one_report()
    {
        var output = Peered(
            Source(""),
            "namespace Wire { public partial class Body : PeerBase { public int Own { get; set; } } "
            + "public class PeerBase { public int Extra { get; set; } } }");

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(output));
        Assert.Contains("Own", report.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Extra", report.GetMessage(), StringComparison.Ordinal);
    }

    private static string HandWritten(params string[] entries) =>
        string.Concat(entries.Select(e => e + "\n"));

    [Fact(DisplayName = "a manifest with no base entry for the type says nothing about its base")]
    public void An_older_manifest_is_silent_about_bases()
    {
        var source = Source(
            "public partial class Inner { public int Z { get; set; } }", " : Inner",
            HandWritten(
                PeerAddedMemberAnalyzerTests.Entry("#ignore", "Neemle.JsonLite.JsonLiteIgnoreAttribute").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Body", "Name").Trim()));
        var compilation = GeneratorCompileHarness.Compile(
            "OlderManifest", source, GeneratorCompileHarness.PlatformReferences());

        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(PeerAddedMemberAnalyzerTests.Reports(compilation));
    }

    [Fact(DisplayName = "a base entry stated twice with two values makes the manifest malformed and silent")]
    public void A_conflicting_base_entry_is_silent()
    {
        var source = Source(
            "public partial class Inner { public int Z { get; set; } }", " : Inner",
            HandWritten(
                PeerAddedMemberAnalyzerTests.Entry("#ignore", "Neemle.JsonLite.JsonLiteIgnoreAttribute").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Body", "Name").Trim(),
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Body\", \"\")]",
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Body\", \"Other\")]"));
        var compilation = GeneratorCompileHarness.Compile(
            "ConflictingBases", source, GeneratorCompileHarness.PlatformReferences());

        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(PeerAddedMemberAnalyzerTests.Reports(compilation));
    }

    [Fact(DisplayName = "a manifest that records an empty base for a type whose final type has one reports the "
                        + "base's members")]
    public void A_recorded_empty_base_against_the_source_base_is_reported()
    {
        var source = Source(
            "public partial class Inner { public int Z { get; set; } }", " : Inner",
            HandWritten(
                PeerAddedMemberAnalyzerTests.Entry("#ignore", "Neemle.JsonLite.JsonLiteIgnoreAttribute").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Body", "Name").Trim(),
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Body\", \"\")]"));
        var compilation = GeneratorCompileHarness.Compile(
            "RecordedEmpty", source, GeneratorCompileHarness.PlatformReferences());

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(compilation));
        Assert.Contains("Z", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the members of a base the recorded chain already held are not reported again")]
    public void The_recorded_chain_is_not_reported_again()
    {
        var source = Source(
            "public partial class Top : Mid { public int TopOnly { get; set; } } "
            + "public partial class Mid { public int MidOnly { get; set; } }",
            " : Top",
            HandWritten(
                PeerAddedMemberAnalyzerTests.Entry("#ignore", "Neemle.JsonLite.JsonLiteIgnoreAttribute").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Body", "Name").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Top", "TopOnly").Trim(),
                PeerAddedMemberAnalyzerTests.Entry("Wire.Mid", "MidOnly").Trim(),
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Body\", \"Wire.Mid\")]",
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Top\", \"Wire.Mid\")]",
                $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}Wire.Mid\", \"\")]"));
        var compilation = GeneratorCompileHarness.Compile(
            "RecordedChain", source, GeneratorCompileHarness.PlatformReferences());

        var report = Assert.Single(PeerAddedMemberAnalyzerTests.Reports(compilation));
        Assert.Equal("Body", At(report));
        Assert.Contains("TopOnly", report.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("MidOnly", report.GetMessage(), StringComparison.Ordinal);
    }
}
