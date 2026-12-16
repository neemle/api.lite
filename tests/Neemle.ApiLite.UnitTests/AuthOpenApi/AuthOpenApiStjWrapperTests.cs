using System.Reflection;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiStjWrapperTests
{
    private const string Types = """
        public enum Color { Red, DarkGreen }
        public class Opening : JsonConverterFactory
        {
            public override bool CanConvert(Type type) =>
                type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Neemle.ApiLite.Optional<>);
            public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
                (JsonConverter)Activator.CreateInstance(typeof(Opened<>).MakeGenericType(type.GenericTypeArguments));
        }
        public class Opened<T> : JsonConverter<Neemle.ApiLite.Optional<T>>
        {
            public override Neemle.ApiLite.Optional<T> Read(
                ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                Neemle.ApiLite.Optional<T>.Of(
                    (T)JsonSerializer.Deserialize(ref reader, options.GetTypeInfo(typeof(T))));
            public override void Write(
                Utf8JsonWriter writer, Neemle.ApiLite.Optional<T> value, JsonSerializerOptions options) { }
        }
        public class Spelled : JsonConverter<Neemle.ApiLite.Optional<int>>
        {
            public override Neemle.ApiLite.Optional<int> Read(
                ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                Neemle.ApiLite.Optional<int>.Of(int.Parse(reader.GetString()));
            public override void Write(
                Utf8JsonWriter writer, Neemle.ApiLite.Optional<int> value, JsonSerializerOptions options) { }
        }
        public class Body
        {
            public Neemle.ApiLite.Optional<string> Note { get; set; }
            public Neemle.ApiLite.Optional<int> Count { get; set; }
            public Neemle.ApiLite.Optional<Color?> Hue { get; set; }
        }

        """;

    private const string Read = "string.Join(\"|\", body.Note.Value, body.Count.Value, body.Hue.Value)";

    private const string Plain = """{"Note":"n","Count":7,"Hue":1}""";

    private const string Wrapped = """
        {"Note":{"IsPresent":true,"Value":"n"},"Count":{"IsPresent":true,"Value":7},
         "Hue":{"IsPresent":true,"Value":1}}
        """;

    private static string Options(string converters) =>
        converters.Length == 0
            ? ""
            : "[JsonSourceGenerationOptions(Converters = new[] { "
              + string.Join(", ", converters.Split(' ').Select(c => "typeof(" + c + ")")) + " })]";

    private static string Members(Assembly assembly)
    {
        var document = SecOpenApi.Document(assembly);
        using var parsed = JsonDocument.Parse(Component(document, "Body"));
        Listed(assembly);
        return string.Join(",", parsed.RootElement.GetProperty("properties").EnumerateObject()
            .Select(member => member.Name + "=" + Inlined(document, member.Value)));
    }

    private static string Inlined(string document, JsonElement schema) =>
        schema.TryGetProperty("$ref", out var reference)
            ? Component(document, reference.GetString()!.Split('/')[^1])
            : schema.GetRawText();

    private static string Record(string value) =>
        "{\"type\":\"object\",\"properties\":{\"IsPresent\":{\"type\":\"boolean\"},\"Value\":{\"type\":\"" + value
        + "\"}}}";

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj an Optional no converter of the application reads is "
                          + "documented as the record the server reads")]
    [InlineData("", "integer", "1")]
    [InlineData("JsonStringEnumConverter", "string", "\"DarkGreen\"")]
    [InlineData("JsonNumberEnumConverter<Color> JsonStringEnumConverter<Color>", "integer", "1")]
    public async Task An_optional_without_a_converter_is_a_record(string converters, string form, string color)
    {
        var assembly = Built(Application(Options(converters), Types, Read));

        Assert.Equal("n|7|DarkGreen", await Posted(assembly, Wrapped.Replace("\"Value\":1", "\"Value\":" + color)));
        Assert.Equal(400, (await Answered(assembly, """{"Note":"n"}""")).Status);
        Assert.Equal(400, (await Answered(assembly, """{"Count":7}""")).Status);
        Assert.Equal(
            "Note=" + Record("string") + ",Count=" + Record("integer") + ",Hue=" + Record(form), Members(assembly));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj a factory of the application keeps the declared type of "
                        + "an Optional")]
    public async Task A_factory_of_the_application_keeps_the_declared_type()
    {
        var assembly = Built(Application(Options("Opening"), Types, Read));

        Assert.Equal("n|7|DarkGreen", await Posted(assembly, Plain));
        Assert.Equal(
            """Note={"type":"string"},Count={"type":"integer"},Hue={"type":"integer"}""", Members(assembly));
    }

    private const string Counting = """
        public class Counting : JsonConverterFactory
        {
            public override bool CanConvert(Type type) => type == typeof(Color);
            public override JsonConverter CreateConverter(Type type, JsonSerializerOptions options) =>
                new JsonNumberEnumConverter<Color>().CreateConverter(type, options);
        }

        """;

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a factory of the application takes no part in the "
                          + "order of the converters")]
    [InlineData("Opening JsonStringEnumConverter", "\"DarkGreen\"", 200)]
    [InlineData("Opening Counting JsonStringEnumConverter", "\"DarkGreen\"", 400)]
    public async Task A_factory_of_the_application_takes_no_part_in_the_order(
        string converters, string color, int status)
    {
        var assembly = Built(Application(Options(converters), Types + Counting, Read));

        Assert.Equal(status, (await Answered(assembly, Plain.Replace("\"Hue\":1", "\"Hue\":" + color))).Status);
        Assert.Equal(
            """Note={"type":"string"},Count={"type":"integer"},Hue={"type":"string"}""", Members(assembly));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj an Optional a listed converter handles claims no shape")]
    [InlineData("Spelled", """{"Note":{"IsPresent":true,"Value":"n"},"Count":"7"}""")]
    [InlineData("Spelled Opening", """{"Note":"n","Count":"7"}""")]
    public async Task A_listed_converter_of_an_optional_claims_no_shape(string converters, string sent)
    {
        var assembly = Built(Application(Options(converters), Types, Read));

        Assert.Equal("n|7|", await Posted(assembly, sent));
        var note = converters == "Spelled" ? Record("string") : """{"type":"string"}""";
        Assert.StartsWith("Note=" + note + ",Count={},Hue=", Members(assembly));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a Clearable or StrictNumeric no converter reads is "
                          + "documented as the object the server reads")]
    [InlineData("Neemle.ApiLite.Clearable<int>")]
    [InlineData("Neemle.ApiLite.StrictNumeric<int>")]
    [InlineData("Neemle.ApiLite.StrictNumeric<int>?")]
    public async Task A_clearable_without_a_converter_is_an_object(string type)
    {
        var assembly = Built(Application(
            "", "public class Body { public " + type + " Level { get; set; } }", "\"read\""));

        Assert.Equal("read", await Posted(assembly, """{"Level":{}}"""));
        Assert.Equal(400, (await Answered(assembly, """{"Level":5}""")).Status);
        Assert.Equal("Level={\"type\":\"object\"}", Listed(assembly));
    }
}
