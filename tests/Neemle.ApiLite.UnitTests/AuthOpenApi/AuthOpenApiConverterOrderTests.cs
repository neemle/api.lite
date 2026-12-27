using System.Reflection;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiConverterOrderTests
{
    private const string Hue = """
        public class Hue : JsonConverter<Color>
        {
            public override Color Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                reader.GetString() == "x" ? Color.DarkGreen : Color.Red;
            public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options) { }
        }

        """;

    private const string Placed = """
        public enum Size { Small, Large }
        public class Inner { public Color Color { get; set; } }
        public class Body
        {
            public Color Color { get; set; }
            public Color? Maybe { get; set; }
            public List<Color> List { get; set; }
            public Color[] Array { get; set; }
            public Dictionary<string, Color> ByName { get; set; }
            public Inner Inner { get; set; }
            public Size Size { get; set; }
        }

        """;

    private const string Read = "string.Join(\"|\", body.Color, body.Maybe, body.List?[0], body.Array?[0], "
        + "body.ByName?[\"k\"], body.Inner?.Color, body.Size)";

    private static string Options(string converters, bool names = false) =>
        "[JsonSourceGenerationOptions(" + (names ? "UseStringEnumConverter = true, " : "") + "Converters = new[] { "
        + string.Join(", ", converters.Split(' ').Select(c => "typeof(" + c + ")")) + " })]";

    private static string Sample(string form, string name) => form switch
    {
        "string" => "\"" + name + "\"",
        "integer" => "1",
        _ => "\"x\"",
    };

    private static string[] Shapes(string value) =>
    [
        "\"Color\":" + value, "\"Maybe\":" + value, "\"List\":[" + value + "]", "\"Array\":[" + value + "]",
        "\"ByName\":{\"k\":" + value + "}", "\"Inner\":{\"Color\":" + value + "}",
    ];

    private static string Form(string form) => form.Length == 0 ? "{}" : "{\"type\":\"" + form + "\"}";

    private static string Members(string color, string size) =>
        "Color=" + color + ",Maybe=" + color + ",List={\"type\":\"array\",\"items\":" + color + "},Array="
        + "{\"type\":\"array\",\"items\":" + color + "},ByName={\"type\":\"object\",\"additionalProperties\":"
        + color + "},Inner={\"$ref\":\"#/components/schemas/Inner\"},Size=" + size;

    private static async Task Reads(Assembly assembly, string color, string size)
    {
        var sent = "{" + string.Join(",", Shapes(Sample(color, "DarkGreen"))) + ",\"Size\":" + Sample(size, "Large")
            + "}";

        Assert.Equal(string.Join("|", Enumerable.Repeat("DarkGreen", 6)) + "|Large", await Posted(assembly, sent));
        if (color != "integer") return;
        foreach (var shape in Shapes("\"DarkGreen\""))
            Assert.Equal(400, (await Answered(assembly, "{" + shape + "}")).Status);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] an enum takes the form of the first listed converter that "
                          + "handles it, and the list comes before UseStringEnumConverter")]
    [InlineData(true, "JsonNumberEnumConverter<Color>", "", "integer", "string")]
    [InlineData(false, "JsonNumberEnumConverter<Color> JsonStringEnumConverter", "", "integer", "string")]
    [InlineData(false, "JsonStringEnumConverter JsonNumberEnumConverter<Color>", "", "string", "string")]
    [InlineData(false, "JsonStringEnumConverter<Color> JsonNumberEnumConverter<Color>", "", "string", "integer")]
    [InlineData(false, "JsonNumberEnumConverter<Color> JsonStringEnumConverter<Color>", "", "integer", "integer")]
    [InlineData(
        false, "JsonNumberEnumConverter<Color>", "[JsonConverter(typeof(JsonStringEnumConverter<Color>))]",
        "integer", "integer")]
    [InlineData(false, "Hue", "", "", "integer")]
    [InlineData(false, "Hue JsonStringEnumConverter", "", "", "string")]
    [InlineData(false, "JsonStringEnumConverter Hue", "", "string", "string")]
    [InlineData(true, "Hue", "", "", "string")]
    public async Task The_listed_converters_apply_in_order(
        bool names, string converters, string attribute, string color, string size)
    {
        var types = attribute + " public enum Color { Red, DarkGreen } " + Hue + Placed;

        var assembly = Built(Application(Options(converters, names), types, Read));

        await Reads(assembly, color, size);
        Assert.Equal(Members(Form(color), Form(size)), Listed(assembly));
        Assert.Equal(
            "{\"type\":\"object\",\"properties\":{\"Color\":" + Form(color) + "},\"required\":[\"Color\"]}",
            Component(SecOpenApi.Document(assembly), "Inner"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a converter on the member comes before a listed number converter")]
    public async Task A_member_converter_comes_before_the_list()
    {
        const string Types = "public enum Color { Red, DarkGreen } public class Body { "
            + "[JsonConverter(typeof(JsonStringEnumConverter<Color>))] public Color Named { get; set; } "
            + "public Color Plain { get; set; } }";

        var assembly = Built(Application(
            Options("JsonNumberEnumConverter<Color>"), Types, "body.Named + \"|\" + body.Plain"));

        Assert.Equal("DarkGreen|DarkGreen", await Posted(assembly, """{"Named":"DarkGreen","Plain":1}"""));
        Assert.Equal("""Named={"type":"string"},Plain={"type":"integer"}""", Listed(assembly));
    }

    private const string Nullables = """
        public enum Color { Red, DarkGreen }
        public record struct Stamp(string Text);
        public abstract class Quoted<T> : JsonConverter<T>
        {
            public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) { }
        }
        public class Days : Quoted<DateTime?>
        {
            public override DateTime? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                reader.GetString() == "" ? null : DateTime.Parse(reader.GetString());
        }
        public class Counts : Quoted<int?>
        {
            public override int? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                int.Parse(reader.GetString());
        }
        public class Stamps : Quoted<Stamp?>
        {
            public override Stamp? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                new Stamp(reader.GetString());
        }
        public class Hues : Quoted<Color?>
        {
            public override Color? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                reader.GetString() == "none" ? null : Color.DarkGreen;
        }
        public class Keys : Quoted<Guid>
        {
            public override Guid Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                new Guid(new byte[16]);
        }
        public class Body
        {
            public DateTime At { get; set; }
            public DateTime? Until { get; set; }
            public List<DateTime> Days { get; set; }
            public int One { get; set; }
            public int? Two { get; set; }
            public Stamp Struct { get; set; }
            public Stamp? Stamped { get; set; }
            public Color Color { get; set; }
            public Color? Hue { get; set; }
            public Guid? Key { get; set; }
        }

        """;

    private const string Kept = "string.Join(\"|\", body.At.Day, body.Until.HasValue, body.Days[0].Day, body.One, "
        + "body.Two, body.Struct.Text, body.Stamped?.Text, body.Color, body.Hue, body.Key.HasValue)";

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a listed converter of a nullable value type covers the nullable "
                        + "member only")]
    public async Task A_converter_of_a_nullable_type_covers_the_nullable_member_only()
    {
        var assembly = Built(Application(
            Options("JsonStringEnumConverter Days Counts Stamps Hues Keys"), Nullables, Kept));

        Assert.Equal("2|False|3|1|2|s|t|DarkGreen|DarkGreen|True", await Posted(
            assembly,
            """
            {"At":"2026-01-02T00:00:00","Until":"","Days":["2026-01-03T00:00:00"],"One":1,"Two":"2",
             "Struct":{"Text":"s"},"Stamped":"t","Color":"DarkGreen","Hue":"y","Key":"k"}
            """));
        Assert.Equal(400, (await Answered(assembly, """{"At":""}""")).Status);
        Assert.Equal(400, (await Answered(assembly, """{"One":"1"}""")).Status);
        Assert.Equal(
            "At={\"type\":\"string\"},Until={},Days={\"type\":\"array\",\"items\":{\"type\":\"string\"}},"
            + "One={\"type\":\"integer\"},Two={},Struct={\"$ref\":\"#/components/schemas/Stamp\"},Stamped={},"
            + "Color={\"type\":\"string\"},Hue={},Key={}",
            Listed(assembly));
    }
}
