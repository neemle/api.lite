using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the arms of PeerAddedMemberAnalyzer that the rows of the other classes leave out:
// a type that shares only its simple name with a manifest type, the base chain of an interface, a struct and a cycle,
// a lookalike of the metadata attribute, and the location a declaration is reported at. The manifests are written by
// hand, as in PeerAddedMemberManifestTests.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberCoverageTests
{
    private const string Hierarchy = """
        namespace Wire
        {
            public partial class Root { public int FromRoot { get; set; } }
            public partial class Middle : Root { public int FromMiddle { get; set; } }
            public partial class Derived : Middle { public int Id { get; set; } }
            public partial interface IFace { int Id { get; } int Extra { get; } }
            public partial struct Pair { public int Id { get; set; } }
        }
        """;

    private static string Base(string key, string value) =>
        $"[assembly: AssemblyMetadata(\"{SeenMembers.BasePrefix}{key}\", \"{value}\")]\n";

    private static string Manifest(string type, string seen) => Entry(type, seen) + Entry("#ignore", "");

    private static string[] Messages(string assemblyAttributes) =>
        [.. Reports(Manual(assemblyAttributes, Attributes, Hierarchy)).Select(d => d.GetMessage())];

    [Fact(DisplayName = "a type that shares only its simple name with a manifest type is not diffed against it")]
    public void A_type_of_the_same_simple_name_is_not_the_manifest_type()
    {
        const string other = "namespace Other { public partial class Body { public int Id { get; set; } "
            + "public int Extra { get; set; } } }";
        var manifest = Manifest("Wire.Body", "Id");

        Assert.Empty(Reports(Manual(manifest, Plain.Replace("Wire", "Wire2"), other)));
        Assert.Single(Reports(Manual(manifest, Plain)));
    }

    [Fact(DisplayName = "a base a peer gave a type reports the base's members, down the chain the manifest did not "
                        + "record")]
    public void A_base_given_by_a_peer_is_reported()
    {
        var messages = Messages(Manifest("Wire.Derived", "Id") + Base("Wire.Derived", ""));

        Assert.Contains("Wire.Derived has public properties FromMiddle, FromRoot", Assert.Single(messages));
    }

    [Fact(DisplayName = "a recorded base chain that is a cycle ends, and a base outside it is still reported")]
    public void A_cycle_in_the_recorded_bases_ends()
    {
        var bases = Base("Wire.Derived", "Wire.Loop") + Base("Wire.Loop", "Wire.Back") + Base("Wire.Back", "Wire.Loop");

        var message = Assert.Single(Messages(Manifest("Wire.Derived", "Id") + bases));

        Assert.Contains("Wire.Derived has public properties FromMiddle, FromRoot", message);
    }

    [Fact(DisplayName = "a base the recorded chain holds is not reported again, and one it does not hold is")]
    public void A_base_in_the_recorded_chain_is_known()
    {
        var derived = Manifest("Wire.Derived", "Id") + Base("Wire.Derived", "Wire.Gone");
        var whole = derived + Base("Wire.Gone", "Wire.Middle") + Base("Wire.Middle", "Wire.Root");
        var short_ = derived + Base("Wire.Gone", "Wire.Middle");

        Assert.Empty(Messages(whole));
        Assert.Contains("Wire.Derived has public property FromRoot", Assert.Single(Messages(short_)));
    }

    [Fact(DisplayName = "a base member the type is already recorded to have is not reported again")]
    public void A_base_member_already_seen_is_not_reported_again()
    {
        var manifest = Manifest("Wire.Derived", "FromRoot,Id") + Base("Wire.Derived", "");

        Assert.Contains("Wire.Derived has public property FromMiddle", Assert.Single(Messages(manifest)));
    }

    private const string Loose = """
        namespace System.Reflection
        {
            [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
            public sealed class AssemblyMetadataAttribute(object key, object value) : Attribute { }
        }
        """;

    [Theory(DisplayName = "an entry whose key or value is a number or a type and not a string is not read, "
                          + "and the entries around it still are")]
    [InlineData("[assembly: AssemblyMetadata(5, \"Id\")]")]
    [InlineData("[assembly: AssemblyMetadata(\"Neemle.ApiLite.SeenMembers.v1:Wire.Body\", 5)]")]
    [InlineData("[assembly: AssemblyMetadata(typeof(int), \"Id\")]")]
    [InlineData("[assembly: AssemblyMetadata(\"Neemle.ApiLite.SeenMembers.v1:Wire.Body\", typeof(int))]")]
    public void A_non_string_is_not_a_manifest_string(string stray)
    {
        var valid = Entry("Wire.Body", "Id") + Entry("#ignore", "");

        Assert.Single(Reports(Manual(valid + stray + "\n", Attributes, Plain, Loose)));
    }

    [Fact(DisplayName = "an interface and a struct have no base to walk, so only their own members are diffed")]
    public void An_interface_and_a_struct_have_no_base_chain()
    {
        var manifest = Manifest("Wire.IFace", "Id") + Base("Wire.IFace", "Wire.Old")
            + Manifest("Wire.Pair", "") + Base("Wire.Pair", "Wire.Old");

        var messages = Messages(manifest);

        Assert.Equal(2, messages.Length);
        Assert.Contains(messages, m => m.Contains("Wire.IFace") && m.Contains("Extra"));
        Assert.Contains(messages, m => m.Contains("Wire.Pair") && m.Contains("Id"));
    }

    [Theory(DisplayName = "an entry that is not an AssemblyMetadata attribute of the System.Reflection namespace, or "
                          + "whose key has no manifest prefix, is not read")]
    [InlineData("namespace Fake { [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)] "
                + "public sealed class AssemblyMetadataAttribute(string a, string b) : Attribute { } }\n"
                + "[assembly: Fake.AssemblyMetadata(\"Neemle.ApiLite.SeenMembers.v1:Wire.Body\", \"Id,Extra\")]", 1)]
    [InlineData("[assembly: AssemblyMetadata(\"some.other.key\", \"Id,Extra\")]", 1)]
    [InlineData("[assembly: AssemblyMetadata(\"Neemle.ApiLite.SeenBases.v1:Wire.Body\", \"Wire.Old\")]", 1)]
    public void A_foreign_entry_is_not_read(string stray, int reports)
    {
        var valid = Entry("Wire.Body", "Id") + Entry("#ignore", "");

        // The assembly entry stands before the row's own namespace, where C# takes it.
        var at = stray.IndexOf("[assembly:", StringComparison.Ordinal);

        Assert.Equal(reports, Reports(Manual(valid + stray[at..] + "\n", stray[..at], Attributes, Plain)).Length);
    }

    private static ImmutableArray<SyntaxReference> Declarations(Compilation compilation, string name) =>
        compilation.GetTypeByMetadataName(name)!.DeclaringSyntaxReferences;

    private static Lazy<Dictionary<SyntaxTree, int>> Order(Compilation compilation, int skip = 0) =>
        new(() => compilation.SyntaxTrees.Skip(skip).Select((t, i) => (t, i)).ToDictionary(p => p.t, p => p.i));

    private static string Text(Location location) => location.SourceTree!.GetText().ToString(location.SourceSpan);

    [Fact(DisplayName = "a type without a declaration is reported nowhere")]
    public void A_type_without_a_declaration_has_no_location() =>
        Assert.Equal(Location.None, PeerAddedMemberAnalyzer.Declaration(
            ImmutableArray<SyntaxReference>.Empty, new(() => []), default));

    [Fact(DisplayName = "a report sits on the name of the type, or on the whole declaration of a kind that has no "
                        + "such name")]
    public void A_report_sits_on_the_name_of_the_type()
    {
        var compilation = Manual("", "public class Named { }\npublic delegate void Callback();");
        var order = Order(compilation);

        Assert.Equal("Named", Text(PeerAddedMemberAnalyzer.Declaration(
            Declarations(compilation, "Named"), order, default)));
        Assert.Equal("public delegate void Callback();", Text(PeerAddedMemberAnalyzer.Declaration(
            Declarations(compilation, "Callback"), order, default)));
    }

    [Fact(DisplayName = "of the declarations of a partial type the one first in the compilation is the one reported, "
                        + "and one in a tree the order does not know comes last")]
    public void The_first_declaration_in_the_compilation_is_reported()
    {
        var first = GeneratorCompileHarness.Parse("public partial class P { }");
        var second = GeneratorCompileHarness.Parse("public partial class P { }");
        var compilation = GeneratorCompileHarness.Compile(
            "Partial", [second, first], GeneratorCompileHarness.PlatformReferences());
        var references = Declarations(compilation, "P");

        var known = PeerAddedMemberAnalyzer.Declaration(references, Order(compilation), default);
        var unknownSecond = PeerAddedMemberAnalyzer.Declaration(references, Order(compilation, skip: 1), default);

        Assert.Same(second, known.SourceTree);
        Assert.Same(first, unknownSecond.SourceTree);
    }

    [Fact(DisplayName = "two declarations in one tree are told apart by where they start")]
    public void Declarations_of_one_tree_are_ordered_by_position()
    {
        var compilation = Manual("", "public partial class P { }\npublic partial class P { int x; }");
        var references = Declarations(compilation, "P").Reverse().ToImmutableArray();

        var at = PeerAddedMemberAnalyzer.Declaration(references, Order(compilation), default);

        var firstDeclared = (BaseTypeDeclarationSyntax)references.OrderBy(r => r.Span.Start).First().GetSyntax();

        Assert.Equal(firstDeclared.Identifier.SpanStart, at.SourceSpan.Start);
        Assert.Equal("P", Text(at));
    }
}
