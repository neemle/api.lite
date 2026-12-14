using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpToolFixture;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): a parameter that is a set of positional records is read member by member, through
// one reader method for each record type, and a member that cannot be read that way is refused with the reason. The
// readers and the refusals are asserted from the generated wrapper and from the diagnostic, as the other MCP tests.
[Trait("Layer", "Unit")]
public sealed class McpToolShapeTests
{
    private const string Records = """
        public sealed record Leaf(string Label, int Count, Guid Key, bool On, double Weight);
        public sealed record Optionals(string? Label, int? Count, Guid? Key, bool? On, double? Weight);
        public sealed record Branch(string Name, System.Collections.Generic.IReadOnlyList<Leaf> Leaves,
            System.Collections.Generic.IReadOnlyList<Leaf>? More);
        public sealed record Node(string Name, System.Collections.Generic.IReadOnlyList<Node>? Children);
        public sealed record Unbindable(Thing Inner);
        public sealed record Dated(DateTime? When);
        public sealed record Valued(Neemle.JsonLite.JsonLiteValue Any);
        public sealed class Plain { public string? Name { get; set; } }
        """;

    private static (string Text, Diagnostic[] Diagnostics) Run(string parameters)
    {
        var source = NoModel(Source(Named(), parameters)).Replace(
            "public sealed record Patch(", Records + "\n            public sealed record Patch(",
            StringComparison.Ordinal);
        var compilation = GeneratorCompileHarness.Compile(
            "McpShapes", source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        return (GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs")),
            [.. run.Diagnostics.Where(d => d.Id.StartsWith("APILITE", StringComparison.Ordinal))]);
    }

    [Fact(DisplayName = "a set of records with required members is read through one reader that names each member's "
                        + "kind when it cannot be read")]
    public void A_set_of_records_has_a_reader()
    {
        var (text, diagnostics) = Run("Guid id, System.Collections.Generic.IReadOnlyList<Leaf>? leaves");

        Assert.Empty(diagnostics);
        Assert.Contains("__McpShape_MatrixFixture_Leaf", text);
        foreach (var kind in new[]
                 { "a string", "a whole number", "a UUID string", "a boolean, unquoted true or false", "a number" })
            Assert.Contains($"\"{kind}\"", text);
        Assert.Contains("TryShapeSet<global::MatrixFixture.Leaf>", text);
    }

    [Fact(DisplayName = "a record with optional members reads them as they come, with no refusal for an absent one")]
    public void Optional_members_have_no_refusal()
    {
        var (text, diagnostics) = Run("Guid id, System.Collections.Generic.List<Optionals>? rows");

        Assert.Empty(diagnostics);
        Assert.Contains("__McpShape_MatrixFixture_Optionals", text);
        Assert.DoesNotContain("ShapeMemberUnreadable", text);
    }

    [Fact(DisplayName = "a record holding a set of records reads that set through its own reader, required or not")]
    public void A_nested_set_has_its_own_reader()
    {
        var (text, diagnostics) = Run("Guid id, System.Collections.Generic.IReadOnlyList<Branch>? branches");

        Assert.Empty(diagnostics);
        Assert.Contains("TryShapeSetAt<global::MatrixFixture.Leaf>", text);
        Assert.Contains("\"an array of objects\"", text);
        Assert.Contains("__McpShape_MatrixFixture_Leaf", text);
        Assert.Contains("__McpShape_MatrixFixture_Branch", text);
    }

    [Fact(DisplayName = "a record that holds a set of itself is read through the one reader it is being built by")]
    public void A_recursive_record_has_one_reader()
    {
        var (text, diagnostics) = Run("Guid id, System.Collections.Generic.IReadOnlyList<Node>? nodes");

        Assert.Empty(diagnostics);
        Assert.Equal(1, text.Split("private static bool __McpShape_MatrixFixture_Node(").Length - 1);
    }

    [Theory(DisplayName = "a set of records one of whose members cannot be read is refused with the member and why")]
    [InlineData("Unbindable", "whose member 'Inner' is MatrixFixture.Thing")]
    [InlineData("Dated", "binds through Neemle.ApiLite.McpArgs.TryDate")]
    [InlineData("Valued", "binds through Neemle.ApiLite.McpArgs.ValueN and is REQUIRED")]
    public void A_member_nothing_can_read_is_refused(string record, string sentence)
    {
        var (_, diagnostics) = Run($"Guid id, System.Collections.Generic.IReadOnlyList<{record}>? rows");

        var reported = Assert.Single(diagnostics);
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a set of neither strings, Guids nor positional records is refused, saying what it is")]
    [InlineData("MatrixFixture.Plain", "is a type with no public constructor whose parameters name its own properties")]
    [InlineData("int[]", "is none of those")]
    public void A_set_of_something_else_is_refused(string element, string sentence)
    {
        var (_, diagnostics) = Run($"Guid id, System.Collections.Generic.List<{element}> rows");

        var reported = Assert.Single(diagnostics);
        Assert.Equal("APILITE007", reported.Id);
        Assert.Contains(sentence, reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a value of any JSON shape is read through the one helper that keeps its kind")]
    public void A_json_value_is_read_through_its_helper()
    {
        var (text, diagnostics) = Run(
            "Guid id, Neemle.JsonLite.JsonLiteValue? any, Neemle.JsonLite.JsonLiteValue every");

        Assert.Empty(diagnostics);
        Assert.Contains("global::Neemle.ApiLite.McpArgs.ValueN(__a, \"any\")", text);
        Assert.Contains("global::Neemle.ApiLite.McpArgs.ValueN(__a, \"every\")", text);
    }

    [Fact(DisplayName = "a host that is internal gets its wrappers in an internal class")]
    public void An_internal_host_has_an_internal_partial()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "McpInternal", NoModel(Source(Named(), "Guid id", hostAccess: "internal")),
                GeneratorCompileHarness.FrameworkReferences()),
            new McpToolGenerator());

        Assert.Contains(
            "internal partial class FixtureHost", GeneratorCompileHarness.Flat(run.Text("ApiLite.McpTools.g.cs")));
    }
}
