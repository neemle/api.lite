using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// The rows of PeerAddedMemberAnalyzerTests that write the manifest by hand instead of running the manifest generator:
// which entries the analyzer reads, which it skips, and that no entry, attribute or value makes it throw (the runner
// would report that as AD0001, which Reports refuses). The helpers and sources are the ones of that class.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberManifestTests
{
    [Fact(DisplayName = "a manifest without the #ignore entry is silent; with it a hand-written manifest reports")]
    public void A_manifest_without_the_ignore_entry_is_silent()
    {
        var types = Entry("Wire.Body", "Id");

        Assert.Empty(Reports(Manual(types, Plain)));
        var report = Assert.Single(Reports(Manual(types + Entry("#ignore", ""), Plain)));
        Assert.Contains("Wire.Body has public property Extra", report.GetMessage());
    }

    [Fact(DisplayName = "a compilation without the ApiLite runtime is silent even with a manifest that would report")]
    public void A_compilation_without_the_runtime_is_silent()
    {
        var manifest = Entry("Wire.Body", "Id") + Entry("#ignore", "");
        var bare = "namespace Wire { public partial class Body { public int Id { get; set; } "
            + "public int Extra { get; set; } } }";

        var without = GeneratorCompileHarness.Compile(
            "Bare",
            "using System.Reflection;\n" + manifest + bare,
            GeneratorCompileHarness.PlatformReferences(p => Path.GetFileName(p) == "Neemle.ApiLite.Runtime.dll"));
        Assert.Null(without.GetTypeByMetadataName("Neemle.ApiLite.ApiControllerAttribute"));
        Assert.Null(without.GetTypeByMetadataName("Neemle.ApiLite.McpToolAttribute"));
        Assert.NotNull(Seen(without, "Wire.Body"));
        Assert.Empty(Reports(without));

        var with = GeneratorCompileHarness.Compile(
            "Bare", "using System.Reflection;\n" + manifest + bare, GeneratorCompileHarness.PlatformReferences());
        Assert.NotNull(with.GetTypeByMetadataName("Neemle.ApiLite.ApiControllerAttribute"));
        Assert.Single(Reports(with));
    }

    [Fact(DisplayName = "the manifest's ignore names apply in the manifest's order, not sorted")]
    public void The_ignore_order_is_the_precedence()
    {
        const string body = """
            namespace Wire
            {
                public partial class Body
                {
                    public int Id { get; set; }
                    [Hide] [Shade(Cond.Never)] public int Extra { get; set; }
                }
            }
            """;
        var types = Entry("Wire.Body", "Id");
        var hideFirst = types + Entry("#ignore", "Wire.HideAttribute,Wire.ShadeAttribute");
        var shadeFirst = types + Entry("#ignore", "Wire.ShadeAttribute,Wire.HideAttribute");

        // Hide decides when it is first: Always, excluded. Shade decides when it is first: Never, kept, so reported.
        Assert.Empty(Reports(Manual(hideFirst, Attributes, body)));
        Assert.Single(Reports(Manual(shadeFirst, Attributes, body)));
    }

    private static readonly GeneratorCompileHarness.Uncompilable Malformed = new(
        "some rows write a manifest entry the compiler refuses",
        "CS0616 'Missing' is not an attribute class",
        "CS1503 Argument 2: cannot convert from 'int' to 'string?'",
        "CS7036 There is no argument given that corresponds to the required parameter 'value' of "
        + "'AssemblyMetadataAttribute.");

    [Theory(DisplayName = "a malformed manifest entry never throws: it is skipped, the entries around it still count")]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Body", null)]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata(null, "Id")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:#ignore", null)]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Body")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Other", 5)]""", 1)]
    [InlineData("""[assembly: Missing("Neemle.ApiLite.SeenMembers.v1:Wire.Other", "X")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:", "X")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Missing", "X")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:#ignore", "")]""", 1)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id,Extra")]""", 0)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:Wire.Body", "Id,Other")]""", 0)]
    [InlineData("""[assembly: AssemblyMetadata("Neemle.ApiLite.SeenMembers.v1:#ignore", "Wire.HideAttribute")]""", 0)]
    public void A_malformed_entry_is_skipped_and_never_crashes(string stray, int reports)
    {
        // The valid manifest says Body = Id (so Extra is added) with no ignore names; the stray entry follows it. Rows
        // that repeat a key with another value make the manifest malformed (silent), rows that repeat it with the same
        // value change nothing, and a row that adds nothing but junk leaves the one report standing.
        var valid = Entry("Wire.Body", "Id") + Entry("#ignore", "");
        var output = Manual(Malformed, valid + stray + "\n", Attributes, Plain);

        Assert.Equal(reports, Reports(output).Length);
    }

    [Fact(DisplayName = "an entry whose value is null is no entry: with nothing else naming the type, it is silent")]
    public void A_null_value_is_no_entry()
    {
        var entries = Entry("#ignore", "") + $"[assembly: AssemblyMetadata(\"{Prefix}Wire.Body\", null)]\n";

        Assert.Empty(Reports(Manual(entries, Plain)));
    }

    [Fact(DisplayName = "an AssemblyMetadata attribute of another namespace is no manifest")]
    public void A_look_alike_attribute_is_no_manifest()
    {
        const string fake = """
            namespace Fake
            {
                [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
                public sealed class AssemblyMetadataAttribute(string key, string value) : Attribute { }
            }
            """;
        var entries = $"""
            [assembly: Fake.AssemblyMetadata("{Prefix}Wire.Body", "Id")]
            [assembly: Fake.AssemblyMetadata("{Prefix}#ignore", "")]

            """;

        Assert.Empty(Reports(Manual(entries, fake, Plain)));
    }

    private static readonly GeneratorCompileHarness.Uncompilable Hostile = new(
        "a member carries an attribute that does not resolve",
        "CS0616 'Missing' is not an attribute class");

    [Fact(DisplayName = "an array-valued Condition and an attribute that does not resolve crash nothing")]
    public void Hostile_attributes_on_a_member_do_not_crash_the_diff()
    {
        const string body = """
            namespace Wire
            {
                public sealed class FoldAttribute : Attribute { public int[] Condition { get; set; } = []; }

                public partial class Body
                {
                    public int Id { get; set; }
                    [Fold(Condition = new int[] { 1 })] public int Folded { get; set; }
                    [Missing] public int Broken { get; set; }
                }
            }
            """;
        var manifest = Entry("Wire.Body", "Id")
            + Entry("#ignore", "Wire.FoldAttribute,Wire.MissingAttribute,,Not.A.Type, ");
        var output = Manual(Hostile, manifest, body);

        var report = Assert.Single(Reports(output));
        Assert.Contains("Wire.Body has public properties Broken, Folded", report.GetMessage());
    }
}
