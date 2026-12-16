using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodySchemaTests
{
    private const string Text = """{"type":"string"}""";
    private const string Whole = """{"type":"integer"}""";
    private const string Number = """{"type":"number"}""";
    private const string Object = """{"type":"object"}""";
    private const string Any = "{}";
    private const string Line = """{"$ref":"#/components/schemas/Line"}""";
    private const string Point = """{"$ref":"#/components/schemas/Point"}""";
    private const string Texts = """{"type":"array","items":{"type":"string"}}""";
    private const string Wholes = """{"type":"array","items":{"type":"integer"}}""";
    private const string Lines = """{"type":"array","items":{"$ref":"#/components/schemas/Line"}}""";
    private const string ByName = """{"type":"object","additionalProperties":{"$ref":"#/components/schemas/Line"}}""";

    private const string Result = "public System.Threading.Tasks.Task<Microsoft.AspNetCore.Http.IResult>";

    private const string Types = """
        namespace Shapes
        {
            using System.Text.Json.Serialization;
            using Neemle.JsonLite;
            public class Line { public string Sku { get; set; } }
            public record struct Point(int X);
            public enum Color { Red, DarkGreen }
            [JsonConverter(typeof(JsonStringEnumConverter))] public enum Size { Small }
            [JsonLiteStringEnum] public enum Tone { Low }
            public interface IShape { }
            [JsonConverter(typeof(object))] public class Odd { public int Value { get; set; } }
        }
        namespace Systems { public class Thing { } }
        public class Rootless { }
        """;

    internal static string Controller(params (string Route, string Type)[] actions) =>
        "namespace Host { [Neemle.ApiLite.ApiController(\"\")] public class C { " + string.Join(" ", actions.Select(
            (a, i) => "[Neemle.ApiLite.Post(\"" + a.Route + "\")] " + Result + " A" + i + "(" + a.Type
                + " body) => System.Threading.Tasks.Task.FromResult(Microsoft.AspNetCore.Http.Results.Ok());"))
        + " } }";

    private static string Unchecked(
        string source, BuildProperties? properties, params MetadataReference[] more)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "BodySchema", source, [.. GeneratorCompileHarness.PlatformReferences(), .. more], nullable: false);
        var run = GeneratorCompileHarness.Run(compilation, properties ?? BuildProperties.None, new OpenApiGenerator());
        return SecOpenApi.Document(GeneratorCompileHarness.EmitAndLoad(run));
    }

    internal static string Document(
        string source, BuildProperties? properties = null, params MetadataReference[] more)
    {
        var document = Unchecked(source, properties, more);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var strict = JsonDocument.Parse(document, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return document;
    }

    internal static string Component(string document, string name)
    {
        using var parsed = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = 256 });
        return parsed.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(name).GetRawText();
    }

    internal static string[] Names(string document)
    {
        using var parsed = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = 256 });
        var schemas = parsed.RootElement.GetProperty("components").GetProperty("schemas");
        return [.. schemas.EnumerateObject().Select(s => s.Name)];
    }

    internal static string Request(string document, string route)
    {
        using var parsed = JsonDocument.Parse(document, new JsonDocumentOptions { MaxDepth = 256 });
        return parsed.RootElement.GetProperty("paths").GetProperty(route).GetProperty("post")
            .GetProperty("requestBody").GetProperty("content").GetProperty("application/json").GetProperty("schema")
            .GetRawText();
    }

    private static string Property(string type, string attribute)
    {
        var source = Types + "namespace Shapes { public class Body { " + attribute + " public " + type
            + " Value { get; set; } } }" + Controller(("a", "Shapes.Body"));
        using var parsed = JsonDocument.Parse(Component(Document(source), "Body"));
        return parsed.RootElement.GetProperty("properties").GetProperty("value").GetRawText();
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a body member is documented as the JSON the server reads")]
    [InlineData("string", Text)]
    [InlineData("char", Text)]
    [InlineData("System.Guid", Text)]
    [InlineData("System.DateTime", Text)]
    [InlineData("System.DateTimeOffset?", Text)]
    [InlineData("System.DateOnly", Text)]
    [InlineData("System.TimeOnly", Text)]
    [InlineData("System.TimeSpan", Text)]
    [InlineData("System.Uri", Text)]
    [InlineData("byte[]", Text)]
    [InlineData("bool", """{"type":"boolean"}""")]
    [InlineData("byte", Whole)]
    [InlineData("sbyte", Whole)]
    [InlineData("short", Whole)]
    [InlineData("ushort", Whole)]
    [InlineData("int?", Whole)]
    [InlineData("uint", Whole)]
    [InlineData("long", Whole)]
    [InlineData("ulong", Whole)]
    [InlineData("float?", Number)]
    [InlineData("double", Number)]
    [InlineData("decimal", Number)]
    public void A_scalar_member_has_its_type(string type, string expected) =>
        Assert.Equal(expected, Property(type, ""));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a collection, dictionary, object or wrapper member is documented "
                          + "as the JSON the server reads")]
    [InlineData("string[]", Texts)]
    [InlineData("System.Collections.Generic.List<string>", Texts)]
    [InlineData("System.Collections.Generic.List<Shapes.Line>", Lines)]
    [InlineData("System.Collections.Generic.IEnumerable<int>", Wholes)]
    [InlineData("System.Collections.Generic.HashSet<int>", Wholes)]
    [InlineData(
        "System.Collections.Generic.IReadOnlyList<System.Collections.Generic.List<int>>",
        """{"type":"array","items":{"type":"array","items":{"type":"integer"}}}""")]
    [InlineData("System.Collections.Generic.Dictionary<string, Shapes.Line>", ByName)]
    [InlineData("System.Collections.Generic.IDictionary<string, Shapes.Line>", ByName)]
    [InlineData(
        "System.Collections.Generic.IReadOnlyDictionary<string, string[]>",
        """{"type":"object","additionalProperties":{"type":"array","items":{"type":"string"}}}""")]
    [InlineData("Shapes.Line", Line)]
    [InlineData("Shapes.Line?", Line)]
    [InlineData("Shapes.Point", Point)]
    [InlineData("Shapes.Point?", Point)]
    [InlineData("Neemle.ApiLite.Optional<int>", Whole)]
    [InlineData("Neemle.ApiLite.Optional<Shapes.Line>", Line)]
    [InlineData("Neemle.ApiLite.Clearable<int>", Whole)]
    [InlineData("Neemle.ApiLite.StrictNumeric<int>?", Whole)]
    [InlineData("Neemle.ApiLite.McpFragmentValue<int>", Whole)]
    [InlineData("Neemle.ApiLite.ConfiguredFieldMap", Object)]
    [InlineData("Neemle.ApiLite.FieldObjectValue", Object)]
    [InlineData("Systems.Thing", """{"$ref":"#/components/schemas/Thing"}""")]
    [InlineData("Rootless", """{"$ref":"#/components/schemas/Rootless"}""")]
    public void A_shaped_member_has_its_shape(string type, string expected) =>
        Assert.Equal(expected, Property(type, ""));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a member with no known shape is documented as any JSON")]
    [InlineData("object")]
    [InlineData("dynamic")]
    [InlineData("System.Text.Json.JsonElement")]
    [InlineData("System.Text.Json.JsonElement?")]
    [InlineData("Neemle.JsonLite.JsonLiteValue")]
    [InlineData("Shapes.IShape")]
    [InlineData("Shapes.Odd")]
    [InlineData("System.Collections.Generic.KeyValuePair<string, int>")]
    [InlineData("System.Version")]
    [InlineData("System.Action")]
    [InlineData("Microsoft.Extensions.DependencyInjection.ServiceDescriptor")]
    public void An_unknown_member_is_any_json(string type) => Assert.Equal(Any, Property(type, ""));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] an enum member is a string where the codec writes names and an "
                          + "integer elsewhere")]
    [InlineData("Shapes.Color", "", Whole)]
    [InlineData("Shapes.Color?", "", Whole)]
    [InlineData("Shapes.Size", "", Text)]
    [InlineData("Shapes.Tone", "", Text)]
    [InlineData("Shapes.Color", "[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json."
                                + "Serialization.JsonStringEnumConverter))]", Text)]
    [InlineData("Shapes.Color?", "[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json."
                                 + "Serialization.JsonStringEnumConverter<Shapes.Color>))]", Text)]
    [InlineData("Shapes.Color", "[Neemle.JsonLite.JsonLiteStringEnum]", Text)]
    [InlineData("Neemle.ApiLite.Optional<Shapes.Color>", "[Neemle.JsonLite.JsonLiteStringEnum]", Whole)]
    [InlineData("System.Collections.Generic.List<Shapes.Color>", "[Neemle.JsonLite.JsonLiteStringEnum]", Wholes)]
    [InlineData("System.Collections.Generic.List<Shapes.Size>", "", Texts)]
    [InlineData("int", "[System.Text.Json.Serialization.JsonConverter(typeof(object))]", Any)]
    [InlineData("int", "[System.Text.Json.Serialization.JsonConverter(null)]", Any)]
    [InlineData("Shapes.Color", "[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json."
                                + "Serialization.JsonNumberEnumConverter<Shapes.Tone>))]", Any)]
    public void An_enum_member_follows_the_codec(string type, string attribute, string expected) =>
        Assert.Equal(expected, Property(type, attribute));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] an array, list or dictionary body is inline, and an object body "
                          + "is a reference")]
    [InlineData("System.Collections.Generic.List<Shapes.Line>", Lines, "Line")]
    [InlineData("Shapes.Line[]", Lines, "Line")]
    [InlineData("System.Collections.Generic.Dictionary<string, Shapes.Line>", ByName, "Line")]
    [InlineData("Shapes.Line", Line, "Line")]
    [InlineData("Shapes.Point?", Point, "Point")]
    [InlineData("System.Text.Json.JsonElement", Any, "")]
    [InlineData("Neemle.ApiLite.ConfiguredFieldMap", Object, "")]
    public void A_body_has_its_shape(string type, string expected, string components)
    {
        var document = Document(Types + Controller(("a", type)));

        Assert.Equal(expected, Request(document, "/a"));
        Assert.Equal(components, string.Join(",", Names(document)));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a type that holds itself or another that holds it is a reference")]
    public void Recursion_ends()
    {
        var source = "namespace R { public class Node { public Node[] Children { get; set; } public Node Next "
            + "{ get; set; } } public class A { public B Other { get; set; } } public class B { public A Back "
            + "{ get; set; } } }" + Controller(("node", "R.Node"), ("a", "R.A"));

        var document = Document(source);

        Assert.Equal(["Node", "A", "B"], Names(document));
        using var node = JsonDocument.Parse(Component(document, "Node"));
        var members = node.RootElement.GetProperty("properties");
        Assert.Equal(
            """{"type":"array","items":{"$ref":"#/components/schemas/Node"}}""",
            members.GetProperty("children").GetRawText());
        Assert.Equal("""{"$ref":"#/components/schemas/Node"}""", members.GetProperty("next").GetRawText());
        Assert.Contains("\"back\":{\"$ref\":\"#/components/schemas/A\"}", Component(document, "B"));
    }

    [Fact(
        DisplayName = "[UC-030] [APIL-131 AC1] a generic that grows its own argument ends at the depth limit",
        Timeout = 60_000)]
    public async Task A_growing_generic_ends()
    {
        var source = "namespace R { public class Grow<T> { public Grow<System.Collections.Generic.List<T>> Next "
            + "{ get; set; } } }" + Controller(("a", "R.Grow<int>"));

        var document = await Task.Run(() => Document(source));

        Assert.Equal(64, Names(document).Length);
        Assert.Single(Names(document), n => Component(document, n).Contains("\"next\":{}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a type that is a collection of itself ends at the depth limit")]
    public void A_collection_of_itself_ends()
    {
        var source = "namespace R { public class Tree : System.Collections.Generic.List<Tree> { } }"
            + Controller(("a", "R.Tree"));

        var document = Unchecked(source, null);

        Assert.Equal(64, Request(document, "/a").Split("\"array\"").Length - 1);
        Assert.Empty(Names(document));
    }

    private const string Family = """
        namespace Family
        {
            using System.Text.Json.Serialization;
            using Neemle.ApiLite.Validation;
            public class Base
            {
                [JsonPropertyName("base_id")] public virtual string Id { get; set; }
                public int Age { get; set; }
                [JsonIgnore] public virtual string Hidden { get; set; }
                public virtual string Kept { get; set; }
                public string Origin { get; set; }
            }
            public class Derived : Base
            {
                public override string Id { get; set; }
                public new string Age { get; set; }
                public override string Hidden { get; set; }
                [JsonIgnore] public override string Kept { get; set; }
                public string Own { get; set; }
                [JsonPropertyName("sku_code")][Required] public string Sku { get; set; }
                [Neemle.ApiLite.WireIgnore] public string Secret { get; set; }
                [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string Note { get; set; }
                public string URLValue { get; set; }
                [Neemle.JsonLite.JsonLiteName("lite")][JsonPropertyName("other")] public string Both { get; set; }
                public static string Shared { get; set; }
                public string this[int i] => "";
                public string Sink { set { } }
            }
        }
        """;

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] the members of a body are those of its type and base types, "
                          + "under the names the codec of the build reads")]
    [InlineData("jsonlite", "base_id,age,origin,own,sku_code,note,urlValue,lite")]
    [InlineData("stj", "id,age,hidden,origin,own,sku_code,note,urlValue,other")]
    public void Members_are_those_the_codec_reads(string json, string expected)
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteJson"] = json,
        });

        var document = Document(Family + Controller(("a", "Family.Derived")), properties);

        using var parsed = JsonDocument.Parse(Component(document, "Derived"));
        var members = parsed.RootElement.GetProperty("properties");
        Assert.Equal(expected, string.Join(",", members.EnumerateObject().Select(m => m.Name)));
        Assert.Equal("""["sku_code"]""", parsed.RootElement.GetProperty("required").GetRawText());
        Assert.Equal(Text, members.GetProperty("age").GetRawText());
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a body type of a referenced assembly is documented with its members")]
    public void A_referenced_type_is_expanded()
    {
        var library = GeneratorCompileHarness.Compile(
            "Library",
            "namespace Lib { public class Base { public int Id { get; set; } } public class Item : Base "
            + "{ public string Sku { get; set; } } }",
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        using var image = new MemoryStream();
        Assert.True(library.Emit(image).Success);

        var document = Document(
            Controller(("a", "System.Collections.Generic.List<Lib.Item>")), null,
            MetadataReference.CreateFromImage(image.ToArray()));

        Assert.Equal(
            """{"type":"object","properties":{"id":{"type":"integer"},"sku":{"type":"string"}}}""",
            Component(document, "Item"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a nested type never takes the plain name of a body type")]
    public void A_nested_type_yields_to_a_body_type()
    {
        var source = "namespace Orders { public class Request { public string Sku { get; set; } } public class "
            + "Order { public Request Inner { get; set; } } } namespace Users { public class Request { public "
            + "string Email { get; set; } } }" + Controller(("users", "Users.Request"), ("orders", "Orders.Order"));

        var document = Document(source);

        Assert.Contains("\"email\"", Component(document, "Request"));
        Assert.Contains("\"sku\"", Component(document, "Request_2"));
        Assert.Contains("\"$ref\":\"#/components/schemas/Request_2\"", Component(document, "Order"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a configured-map point names the member as the codec does")]
    public void A_configured_map_point_uses_the_wire_name()
    {
        var source = "namespace M { public class Body { [Neemle.ApiLite.McpConfiguredMap]"
            + "[System.Text.Json.Serialization.JsonPropertyName(\"field_map\")] public "
            + "System.Collections.Generic.IReadOnlyDictionary<string, object> Fields { get; set; } } }"
            + Controller(("a", "M.Body"));
        var compilation = GeneratorCompileHarness.Compile(
            "BodyMap", source, GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        var openApi = GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        string Constant(string name) => (string)openApi.GetField(name)!.GetRawConstantValue()!;

        var point = Assert.Single(OpenApiDocument.ConfiguredMapPoints([Constant("ConfiguredMaps")]));

        Assert.Equal(("Body", "field_map"), (point.Schema, point.Container));
        Assert.Contains("\"properties\":{\"field_map\":{", Constant("Schemas"));
    }
}
