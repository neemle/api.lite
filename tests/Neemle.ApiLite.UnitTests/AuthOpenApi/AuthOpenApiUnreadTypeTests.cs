using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiUnreadTypeTests
{
    private const string Object = """{"type":"object"}""";

    private static string Body(string type) => "public class Body { public " + type + " Level { get; set; } }";

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj nothing sent for a Clearable or StrictNumeric no "
                          + "converter reads is kept, so no member of it is documented")]
    [InlineData("Neemle.ApiLite.Clearable<int>")]
    [InlineData("Neemle.ApiLite.StrictNumeric<int>")]
    public async Task No_member_of_a_dropped_value_is_documented(string type)
    {
        var assembly = Built(Application(
            "", Body(type), "body.Level.State + \"|\" + body.Level.Value + \"|\" + body.Level.IsSet"));

        Assert.Equal("Unchanged||False", await Posted(assembly, """{"Level":{"State":1,"Value":1,"IsSet":true}}"""));
        Assert.Equal("Level=" + Object, Listed(assembly));
        Assert.Equal(["Body"], Names(SecOpenApi.Document(assembly)));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj such a value is an object without members wherever it "
                          + "stands")]
    [InlineData("Neemle.ApiLite.StrictNumeric<int>?", Object, """{"Level":{}}""")]
    [InlineData(
        "List<Neemle.ApiLite.Clearable<int>>", """{"type":"array","items":{"type":"object"}}""", """{"Level":[{}]}""")]
    [InlineData(
        "Dictionary<string, Neemle.ApiLite.StrictNumeric<int>>",
        """{"type":"object","additionalProperties":{"type":"object"}}""", """{"Level":{"k":{}}}""")]
    public async Task A_dropped_value_is_an_object_without_members(string type, string expected, string sent)
    {
        var assembly = Built(Application("", Body(type), "\"read\""));

        Assert.Equal("read", await Posted(assembly, sent));
        Assert.Equal("Level=" + expected, Listed(assembly));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a type System.Text.Json reads no value of claims no "
                          + "shape")]
    [InlineData("Neemle.ApiLite.ConfiguredFieldMap", "{}", """{"Level":{}}""")]
    [InlineData("Neemle.ApiLite.ConfiguredFieldMap?", "{}", """{"Level":{"a":1}}""")]
    [InlineData(
        "List<Neemle.ApiLite.ConfiguredFieldMap>", """{"type":"array","items":{}}""", """{"Level":[{}]}""")]
    [InlineData("Neemle.ApiLite.FieldObjectValue", "{}", """{"Level":{}}""")]
    [InlineData("Neemle.ApiLite.McpFragmentValue<string>", "{}", """{"Level":{}}""")]
    [InlineData("Neemle.ApiLite.McpFragmentValue<int>", "{}", """{"Level":{}}""")]
    public async Task A_type_no_value_of_which_is_read_claims_no_shape(string type, string expected, string sent)
    {
        var assembly = Built(Application("", Body(type), "\"read\""));

        Assert.Equal((400, """{"error":"invalid JSON body"}"""), await Answered(assembly, sent));
        Assert.Equal("Level=" + expected, Listed(assembly));
    }

    private const string Maps = """
        public class Maps : JsonConverter<Neemle.ApiLite.ConfiguredFieldMap>
        {
            public override Neemle.ApiLite.ConfiguredFieldMap Read(
                ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
                Neemle.ApiLite.ConfiguredFieldMap.From(
                    new Dictionary<string, object> { ["name"] = reader.GetString() });
            public override void Write(
                Utf8JsonWriter writer, Neemle.ApiLite.ConfiguredFieldMap value, JsonSerializerOptions options) { }
        }

        """;

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a converter of a map decides what is read, so the map "
                          + "claims no shape")]
    [InlineData("[JsonSourceGenerationOptions(Converters = new[] { typeof(Maps) })]", "")]
    [InlineData("", "[JsonConverter(typeof(Maps))] ")]
    public async Task A_converted_map_claims_no_shape(string options, string attribute)
    {
        var types = Maps + "public class Body { " + attribute
            + "public Neemle.ApiLite.ConfiguredFieldMap Level { get; set; } }";

        var assembly = Built(Application(options, types, "(string)body.Level[\"name\"]"));

        Assert.Equal("x", await Posted(assembly, """{"Level":"x"}"""));
        Assert.Equal(400, (await Answered(assembly, """{"Level":{}}""")).Status);
        Assert.Equal("Level={}", Listed(assembly));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under the default path a map stays an object")]
    public void A_map_stays_an_object_on_the_default_path()
    {
        var document = Document("namespace S { " + Body("Neemle.ApiLite.ConfiguredFieldMap") + " }"
            + Controller(("a", "S.Body")));

        using var parsed = JsonDocument.Parse(Component(document, "Body"));
        Assert.Equal(Object, parsed.RootElement.GetProperty("properties").GetProperty("level").GetRawText());
    }
}
