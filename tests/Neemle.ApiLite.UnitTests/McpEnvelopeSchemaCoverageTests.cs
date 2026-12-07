using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 (Generator, unit stage): the refusals and the shapes of the envelope schema walk that the shape tests do not
// reach: an envelope with nothing to describe, a fragment the generator will not publish (every way its text can be
// malformed, and every well-formed token), a constant stated twice or on an object, prose stated twice, a value of any
// JSON shape, and the helpers the walk asks of a type (its element, its map value, its scalar). Each row names the
// arm it pins by the text of the refusal it expects, or by the schema it writes.
[Trait("Layer", "Unit")]
public sealed class McpEnvelopeSchemaCoverageTests
{
    private static CSharpCompilationHolder Holder(string source) => new(source);

    private sealed class CSharpCompilationHolder
    {
        internal readonly Microsoft.CodeAnalysis.CSharp.CSharpCompilation Compilation;

        internal CSharpCompilationHolder(string source)
        {
            Compilation = GeneratorCompileHarness.Compile(
                "Envelope_" + Guid.NewGuid().ToString("N"),
                "#nullable enable\nusing System; using System.Collections.Generic; using Neemle.ApiLite; namespace Probe;\n" + source,
                GeneratorCompileHarness.PlatformReferences());
            Assert.Empty(Compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        }

        internal INamedTypeSymbol Type(string name) =>
            Compilation.GetTypeByMetadataName("Probe." + name) ?? throw new InvalidOperationException(name);
    }

    private static (string? Schema, string Error) Build(string source, string root = "Root")
    {
        var holder = Holder(source);
        var schema = McpEnvelopeSchema.Build(
            holder.Compilation, new Dictionary<SyntaxTree, SemanticModel>(), MapProse.Default, holder.Type(root),
            out var error);
        return (schema, error);
    }

    private static string Quoted(string text) =>
        "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r")
        .Replace("\t", "\\t") + "\"";

    [Fact(DisplayName = "an envelope with no serializable property is refused: its schema would describe no keys")]
    public void An_envelope_with_nothing_to_describe_is_refused()
    {
        var (schema, error) = Build("[McpEnvelope] public sealed record Root();");

        Assert.Null(schema);
        Assert.Contains("has no serializable public properties", error);
    }

    [Fact(DisplayName = "a McpFragmentValue property with no [McpSchemaFragment] is refused: nothing to derive")]
    public void A_fragment_value_needs_its_fragment()
    {
        var (schema, error) = Build("[McpEnvelope] public sealed record Root(McpFragmentValue<int> Value);");

        Assert.Null(schema);
        Assert.Contains("whose schema is the one stated on the property", error);
    }

    [Fact(DisplayName = "a fragment and a constant on one property are two statements and are refused")]
    public void A_fragment_and_a_constant_are_refused()
    {
        var stated = Build("""
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaFragment("{\"type\":\"string\"}")] [McpSchemaConst("x")]
                public McpFragmentValue<string> V { get; init; } = null!;
            }
            """);

        Assert.Contains("AND states a constant", stated.Error);
        Assert.Null(stated.Schema);
    }

    private static string Fragment(string text) =>
        $"[McpEnvelope] public sealed class Root {{ [McpSchemaFragment({Quoted(text)})] "
        + "public McpFragmentValue<int> V { get; init; } = null!; }";

    [Theory(DisplayName = "a fragment the generator cannot read is refused with the reason, and none is repaired")]
    [InlineData("[1]", "it is not a JSON object")]
    [InlineData("", "it is not a JSON object")]
    [InlineData("{\"a\":1} x", "it carries text after the closing brace")]
    [InlineData("{}", "it is the empty object")]
    [InlineData("{\"description\":\"d\"}", "it declares its own \"description\"")]
    [InlineData("{\"a\":", "it ends where a value was expected")]
    [InlineData("{a:1}", "a member name is not a quoted string")]
    [InlineData("{\"a\" 1}", "member \"a\" has no ':' after its name")]
    [InlineData("{\"a\":1", "an object is never closed")]
    [InlineData("{\"a\":[1", "an array is never closed")]
    [InlineData("{\"a\":\"x\\", "a string literal ends on a backslash")]
    [InlineData("{\"a\":\"x", "a string literal is never closed")]
    [InlineData("{\"a\":?}", "'?' begins no JSON value this generator recognises")]
    [InlineData("{\"a\":-}", "'-' begins no JSON value this generator recognises")]
    [InlineData("{\"a\":1e}", "a number's exponent has no digits")]
    [InlineData("{\"a\":1e+}", "a number's exponent has no digits")]
    public void A_malformed_fragment_is_refused(string text, string reason)
    {
        var (schema, error) = Build(Fragment(text));

        Assert.Null(schema);
        Assert.Contains(reason, error);
    }

    [Theory(DisplayName = "a well-formed fragment is published as written, minified, with every kind of token")]
    [InlineData("{ \"type\" : \"integer\" }", "{\"type\":\"integer\"}")]
    [InlineData("{\"a\":{}, \"b\":[], \"c\":[1, 2], \"d\":{\"e\":null}}",
        "{\"a\":{},\"b\":[],\"c\":[1,2],\"d\":{\"e\":null}}")]
    [InlineData("{\"a\":true,\"b\":false,\"c\":null}", "{\"a\":true,\"b\":false,\"c\":null}")]
    [InlineData("{\"a\":-1.5,\"b\":2E+3,\"c\":0.5e-2,\"d\":7}", "{\"a\":-1.5,\"b\":2E+3,\"c\":0.5e-2,\"d\":7}")]
    [InlineData("{\"a\":\"q\\\"uote\"}", "{\"a\":\"q\\\"uote\"}")]
    [InlineData("\n\t{\"a\":[{\"b\":1},[2]]}\r\n", "{\"a\":[{\"b\":1},[2]]}")]
    public void A_well_formed_fragment_is_minified(string text, string minified)
    {
        var (schema, error) = Build(Fragment(text));

        Assert.Equal("", error);
        Assert.Contains("\"v\":{" + minified.Substring(1, minified.Length - 2) + "}", schema);
    }

    [Fact(DisplayName = "a property of a record carrying a constant is refused: only a scalar states a const")]
    public void A_constant_on_an_object_is_refused()
    {
        var (schema, error) = Build("""
            public sealed record Inner(string Name);
            [McpEnvelope] public sealed class Root { [McpSchemaConst("x")] public Inner I { get; init; } = null!; }
            """);

        Assert.Null(schema);
        Assert.Contains("carries a const literal, which only a scalar property can", error);
        Assert.Contains("Probe.Inner is an object", error);
    }

    [Fact(DisplayName = "prose on a nested record's property and on its type is refused, one node having room for one; "
                        + "on a list property the two describe different nodes and stand")]
    public void Prose_is_stated_once_per_node()
    {
        var both = Build("""
            [McpSchemaProse("type")] public sealed record Inner(string Name);
            [McpEnvelope] public sealed class Root { [McpSchemaProse("use")] public Inner I { get; init; } = null!; }
            """);
        var list = Build("""
            [McpSchemaProse("type")] public sealed record Inner(string Name);
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaProse("use")] public List<Inner> I { get; init; } = null!;
            }
            """);

        Assert.Null(both.Schema);
        Assert.Contains("carries [McpSchemaProse] AND so does Probe.Inner", both.Error);
        Assert.Contains("\"description\":\"use\"", list.Schema);
        Assert.Contains("\"description\":\"type\"", list.Schema);
    }

    [Fact(DisplayName = "a value of any JSON shape has the empty schema, with its prose when it has one")]
    public void A_json_value_is_the_empty_schema()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                public Neemle.JsonLite.JsonLiteValue Any { get; init; }
                [McpSchemaProse("anything")] public Neemle.JsonLite.JsonLiteValue Described { get; init; }
            }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"any\":{}", schema);
        Assert.Contains("\"described\":{\"description\":\"anything\"}", schema);
    }

    [Fact(DisplayName = "a fragment on a value of any JSON shape narrows it and is not a second statement")]
    public void A_fragment_may_narrow_a_json_value()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                [McpSchemaFragment("{\"type\":\"object\"}")] public Neemle.JsonLite.JsonLiteValue Any { get; init; }
            }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"any\":{\"type\":\"object\"}", schema);
    }

    [Fact(DisplayName = "a constant is the literal the property returns or the one it states, for a string, a bool and "
                        + "a number; a null literal and a computed value state none")]
    public void A_constant_is_a_literal()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                public string Kind => "k";
                public bool Yes => true;
                public bool No => false;
                public int Number => 5;
                public string? Nothing => null;
                public string Computed => Kind + "x";
                [McpSchemaConst("stated")] public string Stated { get; init; } = "";
                [McpSchemaConst(false)] public bool StatedFlag { get; init; }
                [McpSchemaConst(3)] public int StatedNumber { get; init; }
            }
            """);

        Assert.Equal("", error);
        foreach (var expected in new[]
                 {
                     "\"kind\":{\"type\":\"string\",\"const\":\"k\"}", "\"yes\":{\"type\":\"boolean\",\"const\":true}",
                     "\"no\":{\"type\":\"boolean\",\"const\":false}", "\"number\":{\"type\":\"integer\",\"const\":5}",
                     "\"nothing\":{\"type\":[\"string\",\"null\"]}", "\"computed\":{\"type\":\"string\"}",
                     "\"stated\":{\"type\":\"string\",\"const\":\"stated\"}",
                     "\"statedFlag\":{\"type\":\"boolean\",\"const\":false}",
                     "\"statedNumber\":{\"type\":\"integer\",\"const\":3}",
                 })
            Assert.Contains(expected, schema);
    }

    private static string? Disagreement(string property, string stated, bool targetIsProperty = true)
    {
        var holder = Holder($"public sealed class Root {{ {stated} {property} }}");
        var type = holder.Type("Root");
        var symbol = type.GetMembers().Single(m => m is IPropertySymbol);
        var node = symbol.DeclaringSyntaxReferences.Single().GetSyntax();
        var model = holder.Compilation.GetSemanticModel(node.SyntaxTree);
        return McpEnvelopeSchema.Disagreement(
            model, targetIsProperty ? symbol : type, symbol.GetAttributes(), node);
    }

    [Fact(DisplayName = "a stated constant and a returned literal that differ are reported with both, spelt as JSON "
                        + "spells them; that agree, or cannot be compared, are not")]
    public void A_constant_stated_twice_must_agree()
    {
        var text = Disagreement("public string P => \"b\";", "[McpSchemaConst(\"a\")]");
        var flag = Disagreement("public bool P => true;", "[McpSchemaConst(false)]");
        var truth = Disagreement("public bool P => false;", "[McpSchemaConst(true)]");
        var number = Disagreement("public int P => 4;", "[McpSchemaConst(5)]");
        var nothing = Disagreement("public string? P => null;", "[McpSchemaConst(\"a\")]");

        Assert.Contains("carries [McpSchemaConst(\"a\") and returns \"b\"", text);
        Assert.Contains("carries [McpSchemaConst(false) and returns true", flag);
        Assert.Contains("carries [McpSchemaConst(true) and returns false", truth);
        Assert.Contains("carries [McpSchemaConst(5) and returns 4", number);
        Assert.Contains("carries [McpSchemaConst(\"a\") and returns null", nothing);
        Assert.Null(Disagreement("public string P => \"a\";", "[McpSchemaConst(\"a\")]"));
        Assert.Null(Disagreement("public string P => string.Empty;", "[McpSchemaConst(\"a\")]"));
        Assert.Null(Disagreement("public string P => \"b\";", ""));
        Assert.Null(Disagreement("public string P { get; } = \"b\";", "[McpSchemaConst(\"a\")]"));
        Assert.Null(Disagreement("public string P => \"b\";", "[McpSchemaConst(\"a\")]", targetIsProperty: false));
    }

    private const string Types = """
        public sealed class Root
        {
            public IEnumerable<int> EnumerableField = null!; public ICollection<int> CollectionField = null!;
            public IReadOnlyCollection<int> ReadOnlyCollection = null!; public IReadOnlyList<int> ReadOnlyList = null!;
            public IList<int> IListField = null!; public List<int> Concrete = null!; public int[] ArrayField = null!;
            public string Text = ""; public HashSet<int> Set = null!; public int Plain; public int? MaybeInt;
            public Dictionary<string, int> DictField = null!; public IDictionary<string, int> IDictField = null!;
            public IReadOnlyDictionary<string, int> ReadOnlyDictionary = null!;
            public SortedDictionary<string, int> Sorted = null!; public SortedList<string, int> SortedList = null!;
            public Dictionary<int, int> IntKeys = null!;
            public System.Collections.Immutable.ImmutableDictionary<string, int> Immutable = null!;
            public ConfiguredFieldMap Configured = null!;
            public bool Bool; public byte Byte; public sbyte SByte; public short Short; public ushort UShort;
            public uint UInt;
            public long Long; public ulong ULong; public float Float; public double Double; public decimal Decimal;
            public Guid Id; public DateTime Moment; public DateTimeOffset Offset; public object Obj = null!;
            public DayOfWeek Day; public char Letter;
        }
        """;

    private static ITypeSymbol Field(string name) =>
        ((IFieldSymbol)Holder(Types).Type("Root").GetMembers(name).Single()).Type;

    [Theory(DisplayName = "the element of a collection is read only for an array and the six collection interfaces and "
                          + "classes the codec writes as arrays")]
    [InlineData("EnumerableField", "int")]
    [InlineData("CollectionField", "int")]
    [InlineData("ReadOnlyCollection", "int")]
    [InlineData("ReadOnlyList", "int")]
    [InlineData("IListField", "int")]
    [InlineData("Concrete", "int")]
    [InlineData("ArrayField", "int")]
    [InlineData("Text", null)]
    [InlineData("Set", null)]
    [InlineData("Plain", null)]
    [InlineData("MaybeInt", null)]
    public void The_element_is_asked_of_the_type(string field, string? element)
    {
        Assert.Equal(element, McpEnvelopeSchema.Element(Field(field))?.ToDisplayString());
    }

    [Theory(DisplayName = "the value of a map is read for a string-keyed dictionary of the four kinds and for a "
                          + "configured map, and for no other type")]
    [InlineData("DictField", "int")]
    [InlineData("IDictField", "int")]
    [InlineData("ReadOnlyDictionary", "int")]
    [InlineData("Sorted", "int")]
    [InlineData("SortedList", null)]
    [InlineData("IntKeys", null)]
    [InlineData("Immutable", null)]
    [InlineData("Plain", null)]
    [InlineData("Concrete", null)]
    public void The_map_value_is_asked_of_the_type(string field, string? value)
    {
        Assert.Equal(value, McpEnvelopeSchema.MapValue(Field(field))?.ToDisplayString());
    }

    [Fact(DisplayName = "a configured map's value is the value type of the dictionary it is")]
    public void A_configured_map_has_a_value_type()
    {
        Assert.NotNull(McpEnvelopeSchema.MapValue(Field("Configured")));
    }

    [Theory(DisplayName = "a scalar has the JSON type and format it is written with; an enum, an object and a char "
                          + "have none")]
    [InlineData("Bool", "boolean", null)]
    [InlineData("Byte", "integer", null)]
    [InlineData("SByte", "integer", null)]
    [InlineData("Short", "integer", null)]
    [InlineData("UShort", "integer", null)]
    [InlineData("UInt", "integer", null)]
    [InlineData("Long", "integer", null)]
    [InlineData("ULong", "integer", null)]
    [InlineData("Float", "number", null)]
    [InlineData("Double", "number", null)]
    [InlineData("Decimal", "number", null)]
    [InlineData("Text", "string", null)]
    [InlineData("Id", "string", "uuid")]
    [InlineData("Moment", "string", "date-time")]
    [InlineData("Offset", "string", "date-time")]
    [InlineData("Day", null, null)]
    [InlineData("Obj", null, null)]
    [InlineData("Letter", null, null)]
    public void A_scalar_is_asked_of_the_type(string field, string? type, string? format)
    {
        var scalar = McpEnvelopeSchema.Scalar(Field(field));

        Assert.Equal(type, scalar?.Type);
        Assert.Equal(format, scalar?.Format);
    }

    [Fact(DisplayName = "a nullable value type unwraps to its type, nullable; an annotated reference type is "
                        + "nullable, an unannotated one is not")]
    public void Unwrapping_reads_the_annotation()
    {
        var (valueTarget, valueNullable) = McpEnvelopeSchema.Unwrap(Field("MaybeInt"));
        var (plainTarget, plainNullable) = McpEnvelopeSchema.Unwrap(Field("Plain"));
        var (textTarget, textNullable) = McpEnvelopeSchema.Unwrap(Field("Text"));

        Assert.Equal(("int", true), (valueTarget.ToDisplayString(), valueNullable));
        Assert.Equal(("int", false), (plainTarget.ToDisplayString(), plainNullable));
        Assert.Equal(("string", false), (textTarget.ToDisplayString(), textNullable));
    }

    [Fact(DisplayName = "the text of a schema is written as JSON writes it: a quote, a backslash and every control "
                        + "character escaped, anything else as it is")]
    public void Json_escapes_what_json_escapes()
    {
        Assert.Equal("\"a\\\\b\\\"c\\bd\\fe\\nf\\rg\\th\\u0001i\\u001fj é k\"",
            McpEnvelopeSchema.Json("a\\b\"c\bd\fe\nf\rg\th\u0001i\u001fj é k"));
        Assert.Equal("\"\"", McpEnvelopeSchema.Json(""));
    }

    [Fact(DisplayName = "a property's JSON name is the one a name attribute states, the camel-cased name otherwise")]
    public void A_name_is_stated_or_camel_cased()
    {
        var (schema, error) = Build("""
            [McpEnvelope] public sealed class Root
            {
                [System.Text.Json.Serialization.JsonPropertyName("spelt")] public int First { get; init; }
                [Neemle.JsonLite.JsonLiteName("lite")] public int Second { get; init; }
                public int ThirdOne { get; init; }
            }
            """);

        Assert.Equal("", error);
        Assert.Contains("\"spelt\":{", schema);
        Assert.Contains("\"lite\":{", schema);
        Assert.Contains("\"thirdOne\":{", schema);
    }
}
