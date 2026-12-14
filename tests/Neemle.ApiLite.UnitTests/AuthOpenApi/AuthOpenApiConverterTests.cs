using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiConverterTests
{
    private const string Converters = """
        public class Money { public decimal Amount { get; set; } public string Text { get; set; } }
        public record struct Stamp(string Text);
        public class MoneyConverter : JsonConverter<Money>
        {
            public override Money Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                new Money { Text = reader.GetString() };
            public override void Write(Utf8JsonWriter writer, Money value, JsonSerializerOptions options) { }
        }
        public class StampConverter : JsonConverter<Stamp?>
        {
            public override Stamp? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                new Stamp(reader.GetString());
            public override void Write(Utf8JsonWriter writer, Stamp? value, JsonSerializerOptions options) { }
        }
        public abstract class Quoted<T> : JsonConverter<T>
        {
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) { }
        }
        public class CountConverter : Quoted<long>
        {
            public override long Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                long.Parse(reader.GetString());
        }
        public class CsvConverter : Quoted<List<string>>
        {
            public override List<string> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                reader.GetString().Split(';').ToList();
        }

        """;

    private static string Members(string attributed, string counted) =>
        "public class Body { public Money Price { get; set; } public List<Money> Prices { get; set; } "
        + "public Dictionary<string, Money> ByName { get; set; } " + counted + " public long Count { get; set; } "
        + attributed + " public List<string> Tags { get; set; } public string Note { get; set; } "
        + "public int Plain { get; set; } }";

    private const string Read = "string.Join(\"|\", body.Price.Text, body.Prices[0].Text, body.ByName[\"k\"].Text, "
        + "body.Count, string.Join(\",\", body.Tags), body.Note, body.Plain)";

    private const string Sent = """
        {"Price":"five","Prices":["six"],"ByName":{"k":"seven"},"Count":"12","Tags":"a;b","Note":"n","Plain":3}
        """;

    private const string Unshaped = "Price={},Prices={\"type\":\"array\",\"items\":{}},"
        + "ByName={\"type\":\"object\",\"additionalProperties\":{}},Count={},Tags={},"
        + "Note={\"type\":\"string\"},Plain={\"type\":\"integer\"}";

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a type a converter of the context handles claims no shape")]
    public async Task A_type_a_listed_converter_handles_claims_no_shape()
    {
        const string Options = "[JsonSourceGenerationOptions(Converters = new[] { typeof(MoneyConverter), "
            + "typeof(CountConverter), typeof(CsvConverter) })]";

        var assembly = Built(Application(Options, Converters + Members("", ""), Read));

        Assert.Equal(Unshaped, Listed(assembly));
        Assert.Equal("five|six|seven|12|a,b|n|3", await Posted(assembly, Sent));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a type or member with its own converter claims no shape")]
    public async Task A_converter_attribute_claims_no_shape()
    {
        var types = Converters.Replace("public class Money {", "[JsonConverter(typeof(MoneyConverter))] public "
                + "class Money {") + "public class CountedAttribute : JsonConverterAttribute { public override "
            + "JsonConverter CreateConverter(Type type) => new CountConverter(); }"
            + Members("[JsonConverter(typeof(CsvConverter))]", "[JsonConverter(typeof(CountConverter))]")
                .Replace("public string Note", "[Counted] public long Ignored { get; set; } public string Note");

        var assembly = Built(Application("", types, Read + " + body.Ignored"));

        Assert.Equal(Unshaped.Replace("Note=", "Ignored={\"type\":\"integer\"},Note="), Listed(assembly));
        var sent = Sent.Replace("{\"Price\"", "{\"Ignored\":4,\"Price\"");
        Assert.Equal("five|six|seven|12|a,b|n|34", await Posted(assembly, sent));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a listed converter of a nullable value type covers the type")]
    public async Task A_converter_of_a_nullable_value_type_claims_no_shape()
    {
        const string Body = "public class Body { public Stamp? Stamped { get; set; } }";

        var assembly = Built(Application(
            "[JsonSourceGenerationOptions(Converters = new[] { typeof(StampConverter) })]", Converters + Body,
            "body.Stamped.Value.Text"));

        Assert.Equal("Stamped={}", Listed(assembly));
        Assert.Equal("now", await Posted(assembly, """{"Stamped":"now"}"""));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a body a converter handles claims no shape")]
    public async Task A_converted_body_claims_no_shape()
    {
        const string Types = "public class Body { public string Text { get; set; } } public class Whole : "
            + "JsonConverter<Body> { public override Body Read(ref Utf8JsonReader reader, Type type, "
            + "JsonSerializerOptions options) => new Body { Text = reader.GetString() }; public override void "
            + "Write(Utf8JsonWriter writer, Body value, JsonSerializerOptions options) { } }";

        var assembly = Built(Application(
            "[JsonSourceGenerationOptions(Converters = new[] { typeof(Whole) })]", Types, "body.Text"));

        var document = SecOpenApi.Document(assembly);
        Assert.Equal("{}", Request(document, "/a"));
        Assert.DoesNotContain("#/components/schemas/", document);
        Assert.Equal("five", await Posted(assembly, "\"five\""));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a listed string converter of one enum names that enum only")]
    [InlineData("JsonStringEnumConverter<Color>")]
    [InlineData("Named")]
    public async Task A_listed_string_converter_names_its_enum(string converter)
    {
        const string Types = "public enum Color { Red, DarkGreen } public enum Size { Small, Large } "
            + "public class Named : JsonStringEnumConverter<Color> { } "
            + "public class Body { public Color? Color { get; set; } public Size Size { get; set; } }";

        var assembly = Built(Application(
            "[JsonSourceGenerationOptions(Converters = new[] { typeof(" + converter + ") })]", Types,
            "body.Color + \"|\" + body.Size"));

        Assert.Equal("""Color={"type":"string"},Size={"type":"integer"}""", Listed(assembly));
        Assert.Equal("DarkGreen|Large", await Posted(assembly, """{"Color":"DarkGreen","Size":1}"""));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] what a listed factory converts is not read at build time")]
    public void A_listed_factory_leaves_the_shape()
    {
        const string Types = "public class Money { public string Text { get; set; } } public class Factory : "
            + "JsonConverterFactory { public override bool CanConvert(Type type) => type == typeof(Money); public "
            + "override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) => null; } "
            + "public class Body { public Money Price { get; set; } }";

        var assembly = Built(Application(
            "[JsonSourceGenerationOptions(Converters = new[] { typeof(Factory) })]", Types, "\"\""));

        Assert.Equal("""Price={"$ref":"#/components/schemas/Money"}""", Listed(assembly));
    }
}
