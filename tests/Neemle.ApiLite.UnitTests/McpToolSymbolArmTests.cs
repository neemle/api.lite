using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the two predicates the tool wrapper and the body graph share, asked of a type
// directly: ShapeSetElement (the element of a set that is bound member by member) and BodyShapeOf (the record a
// parameter is bound through). The wrapper asks a binder before it asks them, but the body graph asks them first, so
// a set of strings or Guids (which a binder reads as a whole) and a set of a type with nothing to bind must answer
// "no shape" on their own.
[Trait("Layer", "Unit")]
public sealed class McpToolSymbolArmTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        namespace Probe;
        public sealed record Row(string Name, Guid Id);
        public sealed class Bare { }
        public sealed class Holder
        {
            public List<string> Strings = null!;
            public List<Guid> Guids = null!;
            public List<Row> Rows = null!;
            public IReadOnlyList<Row>? ReadOnlyRows;
            public List<Bare> Bares = null!;
            public List<int> Ints = null!;
            public Row Single = null!;
            public int[] Numbers = null!;
            public string Text = "";
            public HashSet<Row> Hashed = null!;
        }
        """;

    private static readonly Lazy<Microsoft.CodeAnalysis.CSharp.CSharpCompilation> Compilation = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpSymbolArms", Source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    });

    private static ITypeSymbol Member(string name) =>
        ((IFieldSymbol)Compilation.Value.GetTypeByMetadataName("Probe.Holder")!.GetMembers(name).Single()).Type;

    [Theory(DisplayName = "only a set of records with members to bind is a set bound member by member")]
    [InlineData("Strings", null)]
    [InlineData("Guids", null)]
    [InlineData("Rows", "Probe.Row")]
    [InlineData("ReadOnlyRows", "Probe.Row")]
    [InlineData("Bares", null)]
    [InlineData("Ints", null)]
    [InlineData("Single", null)]
    [InlineData("Numbers", null)]
    [InlineData("Text", null)]
    [InlineData("Hashed", null)]
    public void A_set_is_bound_member_by_member_only_for_a_record_with_members(string member, string? element)
    {
        Assert.Equal(element, McpToolGenerator.ShapeSetElement(Member(member))?.ToDisplayString());
    }

    [Theory(DisplayName = "a parameter is bound through a record only when nothing binds it as one argument")]
    [InlineData("Single", "Probe.Row")]
    [InlineData("Strings", null)]
    [InlineData("Rows", null)]
    [InlineData("Bares", null)]
    [InlineData("Numbers", null)]
    [InlineData("Text", null)]
    public void A_body_shape_is_the_record_no_binder_reads(string member, string? shape)
    {
        Assert.Equal(shape, new McpToolGenerator().BodyShapeOf(Member(member))?.ToDisplayString());
    }
}
