using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiStjTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiNumberConverterTests
{
    private const string Whole = """{"type":"integer"}""";
    private const string Text = """{"type":"string"}""";
    private const string Number = "[JsonConverter(typeof(JsonNumberEnumConverter<Color>))] ";
    private const string Listing =
        "[JsonSourceGenerationOptions(Converters = new[] { typeof(JsonStringEnumConverter) })]";
    private const string Option = "[JsonSourceGenerationOptions(UseStringEnumConverter = true)]";

    private const string Read = "body.Color + \"|\" + body.Maybe";

    private static string Types(string onType, string onMember) =>
        onType + "public enum Color { Red, DarkGreen } public class Body { " + onMember
        + "public Color Color { get; set; } " + onMember + "public Color? Maybe { get; set; } }";

    private static string Members(string form) => "Color=" + form + ",Maybe=" + form;

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a number enum converter attribute makes the enum an "
                          + "integer")]
    [InlineData("", "", Number)]
    [InlineData(Option, "", Number)]
    [InlineData(Listing, "", Number)]
    [InlineData("", "[JsonConverter(typeof(JsonStringEnumConverter<Color>))] ", Number)]
    [InlineData("", Number, "")]
    [InlineData(Option, Number, "")]
    public async Task A_number_converter_attribute_is_an_integer(string options, string onType, string onMember)
    {
        var assembly = Built(Application(options, Types(onType, onMember), Read));

        Assert.Equal("DarkGreen|DarkGreen", await Posted(assembly, """{"Color":1,"Maybe":1}"""));
        Assert.Equal(400, (await Answered(assembly, """{"Color":"DarkGreen"}""")).Status);
        Assert.Equal(400, (await Answered(assembly, """{"Maybe":"DarkGreen"}""")).Status);
        Assert.Equal(Members(Whole), Listed(assembly));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj a listed converter comes before a number converter on the "
                        + "enum")]
    public async Task A_listed_converter_comes_before_the_type_attribute()
    {
        var assembly = Built(Application(Listing, Types(Number, ""), Read));

        Assert.Equal(
            "DarkGreen|DarkGreen", await Posted(assembly, """{"Color":"DarkGreen","Maybe":"DarkGreen"}"""));
        Assert.Equal(Members(Text), Listed(assembly));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj a number converter on the enum reaches list items and "
                        + "dictionary values")]
    public async Task A_type_attribute_reaches_items_and_values()
    {
        var types = Number + "public enum Color { Red, DarkGreen } public class Body { public List<Color> List "
            + "{ get; set; } public Dictionary<string, Color> ByName { get; set; } }";

        var assembly = Built(Application(Option, types, "body.List[0] + \"|\" + body.ByName[\"k\"]"));

        Assert.Equal("DarkGreen|DarkGreen", await Posted(assembly, """{"List":[1],"ByName":{"k":1}}"""));
        Assert.Equal(
            "List={\"type\":\"array\",\"items\":" + Whole + "},ByName={\"type\":\"object\",\"additionalProperties\":"
            + Whole + "}",
            Listed(assembly));
    }
}
