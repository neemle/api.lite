using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-63: a record that two or more places of an [McpEnvelope] reach and that holds such a record is published once
// under "$defs" and referenced by "$ref"; every other record is written in place, as it always was. The published
// schema is therefore linear in the number of distinct records, and a shape in which no record holds a shared record is
// byte-identical to what it was.
[Trait("Layer", "Unit")]
public sealed class McpSchemaDefinitionsTests
{
    private static string Schema(string source, string root, out string error)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "SchemaDefinitions",
            "#nullable enable\nusing System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
            GeneratorCompileHarness.PlatformReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return McpEnvelopeSchema.Build(
            compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default,
            compilation.GetTypeByMetadataName("Probe." + root)!, out error) ?? "";
    }

    private static JsonElement Document(string schema) => JsonDocument.Parse("{" + schema + "}").RootElement;

    // Address is reached from four places and holds Place, which two places of it reach: Address doubles; Place does
    // not hold a shared record, so it stays in place.
    private const string Shared = """
        [McpEnvelope] public sealed record Root(Address Home, Address Work, Address? Spare, List<Address> Past);
        public sealed record Address(string Street, Place Where, Place Before);
        public sealed record Place(string City);
        """;

    [Fact(DisplayName = "a record two places reach that holds a shared record is defined once under $defs and "
                        + "referenced at each place")]
    public void A_doubling_record_is_defined_once_and_referenced()
    {
        var root = Document(Schema(Shared, "Root", out var error));

        Assert.Equal("", error);
        var properties = root.GetProperty("properties");
        Assert.Equal("#/$defs/Probe.Address", properties.GetProperty("home").GetProperty("$ref").GetString());
        Assert.Equal("#/$defs/Probe.Address", properties.GetProperty("work").GetProperty("$ref").GetString());
        var items = properties.GetProperty("past").GetProperty("items");
        Assert.Equal("#/$defs/Probe.Address", items.GetProperty("$ref").GetString());
        Assert.Equal(new[] { "Probe.Address" }, root.GetProperty("$defs").EnumerateObject().Select(d => d.Name));
    }

    [Fact(DisplayName = "a definition states the required members and the properties, no type, and a reference states "
                        + "its own: object, or object and null where the property is nullable")]
    public void A_definition_has_no_type_and_each_reference_states_its_own()
    {
        var root = Document(Schema(Shared, "Root", out _));

        var address = root.GetProperty("$defs").GetProperty("Probe.Address");
        Assert.False(address.TryGetProperty("type", out _));
        var required = address.GetProperty("required").EnumerateArray().Select(e => e.GetString());
        Assert.Equal(new[] { "street", "where", "before" }, required);
        Assert.Equal("object", root.GetProperty("properties").GetProperty("home").GetProperty("type").GetString());
        var spare = root.GetProperty("properties").GetProperty("spare").GetProperty("type");
        Assert.Equal(new[] { "object", "null" }, spare.EnumerateArray().Select(e => e.GetString()));
    }

    [Fact(DisplayName = "a shared record that holds no shared record stays in place at each of its places: Place is "
                        + "inside the definition twice, not a definition of its own")]
    public void A_shared_record_holding_no_shared_record_stays_in_place()
    {
        var root = Document(Schema(Shared, "Root", out _));

        var properties = root.GetProperty("$defs").GetProperty("Probe.Address").GetProperty("properties");
        foreach (var name in new[] { "where", "before" })
        {
            var place = properties.GetProperty(name);
            Assert.False(place.TryGetProperty("$ref", out _));
            Assert.Equal("object", place.GetProperty("type").GetString());
            Assert.Equal("string", place.GetProperty("properties").GetProperty("city").GetProperty("type").GetString());
        }
    }

    [Fact(DisplayName = "a shape in which no record holds a shared record has no $defs and is written exactly as "
                        + "before, a record two places reach included")]
    public void A_shape_with_no_doubling_record_is_byte_identical()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(string Id, Child Only, Leaf First, List<Leaf> Leaves);
            public sealed record Child(int N);
            public sealed record Leaf(bool Ok);
            """;

        var schema = Schema(source, "Root", out var error);

        const string leaf =
            "{\"type\":\"object\",\"required\":[\"ok\"],\"properties\":{\"ok\":{\"type\":\"boolean\"}}}";
        Assert.Equal("", error);
        Assert.Equal(
            "\"type\":\"object\",\"required\":[\"id\",\"only\",\"first\",\"leaves\"],\"properties\":{"
            + "\"id\":{\"type\":\"string\"},"
            + "\"only\":{\"type\":\"object\",\"required\":[\"n\"],\"properties\":{\"n\":{\"type\":\"integer\"}}},"
            + "\"first\":" + leaf + ","
            + "\"leaves\":{\"type\":\"array\",\"items\":" + leaf + "}}",
            schema);
    }

    [Fact(DisplayName = "a description on a use of a doubling record stays on its own node beside the reference")]
    public void A_description_stays_on_the_node_beside_the_reference()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(
                [property: McpSchemaProse("home address")] Address Home, Address Work);
            public sealed record Address(Place A, Place B);
            public sealed record Place(string City);
            """;

        var properties = Document(Schema(source, "Root", out var error)).GetProperty("properties");

        Assert.Equal("", error);
        Assert.Equal("home address", properties.GetProperty("home").GetProperty("description").GetString());
        Assert.False(properties.GetProperty("work").TryGetProperty("description", out _));
        Assert.Equal("#/$defs/Probe.Address", properties.GetProperty("home").GetProperty("$ref").GetString());
    }

    [Fact(DisplayName = "a doubling record inside a doubling record is a definition that references the other "
                        + "definition")]
    public void Definitions_reference_each_other()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(Outer A, Outer B);
            public sealed record Outer(Inner X, Inner Y);
            public sealed record Inner(Deep P, Deep Q);
            public sealed record Deep(string V);
            """;

        var root = Document(Schema(source, "Root", out var error));

        Assert.Equal("", error);
        var defs = root.GetProperty("$defs");
        Assert.Equal(new[] { "Probe.Inner", "Probe.Outer" }, defs.EnumerateObject().Select(d => d.Name));
        Assert.Equal("#/$defs/Probe.Inner",
            defs.GetProperty("Probe.Outer").GetProperty("properties").GetProperty("x").GetProperty("$ref").GetString());
    }

    [Fact(DisplayName = "a record that reaches a shared record through a record only one place reaches doubles too")]
    public void A_shared_record_holding_a_shared_record_through_an_unshared_one_doubles()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(Outer A, Outer B, Deep C);
            public sealed record Outer(Middle M);
            public sealed record Middle(Deep D);
            public sealed record Deep(string V);
            """;

        var defs = Document(Schema(source, "Root", out var error)).GetProperty("$defs");

        Assert.Equal("", error);
        Assert.Equal(new[] { "Probe.Outer" }, defs.EnumerateObject().Select(d => d.Name));
    }

    [Fact(DisplayName = "every reference resolves to a definition, and the schema is linear in the records: 21 "
                        + "doubling records stay under 8 KB")]
    public void Every_reference_resolves_and_the_size_is_linear()
    {
        var source = "[McpEnvelope] public sealed record N0(N1 A, N1 B);\n";
        for (var i = 1; i < 20; i++) source += $"public sealed record N{i}(N{i + 1} A, N{i + 1} B);\n";
        source += "public sealed record N20(string Value);\n";

        var schema = Schema(source, "N0", out var error);

        Assert.Equal("", error);
        Assert.True(schema.Length < 8192, $"{schema.Length} characters");
        var root = Document(schema);
        var defs = root.GetProperty("$defs");
        Assert.Equal(19, defs.EnumerateObject().Count());
        foreach (var reference in References(root))
            Assert.True(defs.TryGetProperty(reference["#/$defs/".Length..], out _), reference);
    }

    private static IEnumerable<string> References(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
            foreach (var member in node.EnumerateObject())
            {
                if (member.Name == "$ref") yield return member.Value.GetString()!;
                else foreach (var inner in References(member.Value)) yield return inner;
            }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray())
                foreach (var inner in References(item)) yield return inner;
    }

    [Fact(DisplayName = "two records of one name in two enclosing types are two definitions with their own keys")]
    public void Records_of_one_name_get_their_own_definitions()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(One.Item A, One.Item B, Two.Item C, Two.Item D);
            public static class One { public sealed record Item(Tip Left, Tip Right); }
            public static class Two { public sealed record Item(Tip Left, Tip Right); }
            public sealed record Tip(string Text);
            """;

        var root = Document(Schema(source, "Root", out _));

        var names = root.GetProperty("$defs").EnumerateObject().Select(d => d.Name);
        Assert.Equal(new[] { "Probe.One.Item", "Probe.Two.Item" }, names);
    }

    [Fact(DisplayName = "a record that contains itself is still refused")]
    public void A_cycle_is_still_refused()
    {
        const string source = """
            [McpEnvelope] public sealed record Root(Node A, Node B);
            public sealed record Node(Node? Next, string V);
            """;

        Schema(source, "Root", out var error);

        Assert.Contains("contains itself", error, StringComparison.Ordinal);
    }
}
