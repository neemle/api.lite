using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63: the key a shared record is published under in "$defs" names the record and nothing about how a property
// spells its type, so the same record has one key whether the properties that hold it are nullable or not, and the
// "$ref" that points at it is plain ASCII.
[Trait("Layer", "Unit")]
public sealed class McpSchemaDefinitionKeyTests
{
    private const string Types = """
        public sealed record Addr(Tip X, Tip Y);
        public sealed record Tip(string Text);
        """;

    private static JsonElement Document(string source, string root)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaDefinitionKeys",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var schema = McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe." + root)!, out var error);
        Assert.Equal("", error);
        return JsonDocument.Parse("{" + schema + "}").RootElement;
    }

    [Theory(DisplayName = "a record has one key whichever of the properties that hold it are nullable")]
    [InlineData("Addr A, Addr B")]
    [InlineData("Addr? A, Addr? B")]
    [InlineData("Addr? A, Addr B")]
    [InlineData("Addr A, Addr? B")]
    [InlineData("Addr A, List<Addr?> B")]
    public void The_key_does_not_depend_on_the_nullable_annotation(string properties)
    {
        var root = Document($"[McpEnvelope] public sealed record Root({properties});\n" + Types, "Root");

        var names = root.GetProperty("$defs").EnumerateObject().Select(d => d.Name);
        Assert.Equal(new[] { "Probe.Addr" }, names);
        Assert.Contains("\"#/$defs/Probe.Addr\"", root.GetRawText(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a record whose name is not ASCII is published under an ASCII key that its reference resolves")]
    public void A_non_ASCII_type_name_gives_an_ASCII_key()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(Адреса A, Адреса B, Ünï C, Ünï D);
            public sealed record Адреса(Tip X, Tip Y);
            public sealed record Ünï(Tip X, Tip Y);
            public sealed record Tip(string Text);
            """;

        var root = Document(source, "Root");

        var names = root.GetProperty("$defs").EnumerateObject().Select(d => d.Name).ToArray();
        Assert.Equal(2, names.Length);
        Assert.All(names, n => Assert.Matches("^[A-Za-z0-9._]+$", n));
        foreach (var reference in root.GetProperty("properties").EnumerateObject()
                     .Select(p => p.Value.GetProperty("$ref").GetString()!))
        {
            Assert.StartsWith("#/$defs/", reference, StringComparison.Ordinal);
            Assert.Contains(reference["#/$defs/".Length..], names);
        }
    }

    [Theory(DisplayName = "closed generics that differ in the nullability of a type argument are two records, each "
                          + "with its own key and the nullability of its own argument")]
    [InlineData("Box<Addr?> A1, Box<Addr?> A2, Box<Addr> B1, Box<Addr> B2, Addr C")]
    [InlineData("Box<Addr> B1, Box<Addr> B2, Box<Addr?> A1, Box<Addr?> A2, Addr C")]
    public void Generic_arguments_keep_their_nullability_under_their_own_keys(string properties)
    {
        var root = Document($"[McpEnvelope] public sealed record Root({properties});\n"
            + "public sealed record Box<T>(Tip X, Tip Y, T V);\n"
            + "public sealed record Addr(string S);\n"
            + "public sealed record Tip(string Text);\n", "Root");

        var defs = root.GetProperty("$defs");
        Assert.Equal(2, defs.EnumerateObject().Count());
        var properties_ = root.GetProperty("properties");
        string ValueType(string property) => defs
            .GetProperty(properties_.GetProperty(property).GetProperty("$ref").GetString()!["#/$defs/".Length..])
            .GetProperty("properties").GetProperty("v").GetProperty("type").GetRawText();
        Assert.Equal("[\"object\",\"null\"]", ValueType("a1"));
        Assert.Equal("[\"object\",\"null\"]", ValueType("a2"));
        Assert.Equal("\"object\"", ValueType("b1"));
        Assert.Equal("\"object\"", ValueType("b2"));
        Assert.NotEqual(
            properties_.GetProperty("a1").GetProperty("$ref").GetString(),
            properties_.GetProperty("b1").GetProperty("$ref").GetString());
    }
}
