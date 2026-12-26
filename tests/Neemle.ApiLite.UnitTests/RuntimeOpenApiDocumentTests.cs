using System.Text.Json;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): the OpenAPI document composer, the configured-map expansion, the parameter
// checks and the body preview, called directly.
[Trait("Layer", "Unit")]
public sealed class RuntimeOpenApiDocumentTests
{
    [Fact(DisplayName = "the document is composed from the info, the paths, the schemas and the security schemes")]
    public void The_document_is_composed()
    {
        var document = OpenApiDocument.Compose(
            new OpenApiInfo("T \"x\"", "2"), "\"/a\":{}", "\"S\":{}",
            [new OpenApiSecurityScheme("bearer", "http", "bearer"), new OpenApiSecurityScheme(
                "k", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Query, "q"))]);

        Assert.Equal(
            "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"T \\\"x\\\"\",\"version\":\"2\"},\"paths\":{\"/a\":{}},"
            + "\"components\":{\"securitySchemes\":{\"bearer\":{\"type\":\"http\",\"scheme\":\"bearer\"},"
            + "\"k\":{\"type\":\"apiKey\",\"name\":\"q\",\"in\":\"query\"}},\"schemas\":{\"S\":{}}}}",
            document);
        Assert.Contains(
            "\"openapi\":\"3.1.0\"", OpenApiDocument.Compose(new OpenApiInfo("t", "v", "3.1.0"), "", "", []));
        using var parsed = JsonDocument.Parse(document);
        var schemes = parsed.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.Equal(2, schemes.EnumerateObject().Count());
    }

    [Fact(DisplayName = "composing refuses a missing info or a missing list of security schemes")]
    public void Compose_refuses_nulls()
    {
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.Compose(null!, "", "", []));
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.Compose(new OpenApiInfo("t", "v"), "", "", null!));
    }

    [Fact(DisplayName = "merging joins the non-empty fragments with commas and refuses a missing list")]
    public void Merge_joins_the_fragments()
    {
        Assert.Equal("a,b", OpenApiDocument.Merge(["a", "", "b"]));
        Assert.Equal("", OpenApiDocument.Merge([]));
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.Merge(null!));
    }

    [Fact(DisplayName = "configured-map points are read from the merged fragments, none when there are none")]
    public void Points_are_read_from_the_fragments()
    {
        var points = OpenApiDocument.ConfiguredMapPoints(
            ["{\"schema\":\"A\",\"container\":\"c\"}", "", "{\"schema\":\"B\",\"container\":\"d\"}"]);

        Assert.Equal([new ConfiguredMapPoint("A", "c"), new ConfiguredMapPoint("B", "d")], points);
        Assert.Empty(OpenApiDocument.ConfiguredMapPoints([]));
        Assert.Empty(OpenApiDocument.ConfiguredMapPoints([""]));
    }

    private static readonly ConfiguredMapExpansion Expansion = new("map of fields",
    [
        new ConfiguredMapVariant("one", [new ConfiguredMapKey("k", "\"type\":\"string\"", "the k", true),
            new ConfiguredMapKey("m", "\"type\":\"integer\"", "the m", false)]),
        new ConfiguredMapVariant("two", [new ConfiguredMapKey("z", "\"type\":\"boolean\"", "the z", false)]),
    ]);

    [Fact(DisplayName = "a configured map is expanded in its container property only, everything else is kept")]
    public void A_configured_map_is_expanded_where_it_sits()
    {
        const string schemas =
            "\"A\":{\"type\":\"object\",\"properties\":{\"fields\":{\"type\":\"object\",\"description\":\"old\","
            + "\"additionalProperties\":true,\"properties\":{\"x\":{}},\"anyOf\":[{}]},"
            + "\"other\":{\"type\":\"string\"}}},"
            + "\"B\":{\"type\":\"object\"}";

        var expanded = OpenApiDocument.ExpandConfiguredMaps(
            schemas, [new ConfiguredMapPoint("A", "fields")], Expansion);

        Assert.Equal(
            "\"A\":{\"type\":\"object\",\"properties\":{\"fields\":{\"type\":\"object\",\"additionalProperties\":true,"
            + "\"description\":\"map of fields\",\"anyOf\":[{\"title\":\"one\",\"type\":\"object\",\"properties\":"
            + "{\"k\":{\"type\":\"string\",\"description\":\"the k\"},\"m\":{\"type\":\"integer\","
            + "\"description\":\"the m\"}},\"required\":[\"k\"]},{\"title\":\"two\",\"type\":\"object\",\"properties\":"
            + "{\"z\":{\"type\":\"boolean\",\"description\":\"the z\"}}}]},\"other\":{\"type\":\"string\"}}},"
            + "\"B\":{\"type\":\"object\"}",
            expanded);
        using var parsed = JsonDocument.Parse("{" + expanded + "}");
        Assert.Equal(2, parsed.RootElement.EnumerateObject().Count());
    }

    [Fact(DisplayName = "a schema without a point is kept, and an expansion with no variants gives empty properties")]
    public void Expansion_edge_cases()
    {
        const string schemas =
            "\"A\":{\"type\":\"object\",\"properties\":{\"f\":{\"description\":\"d\"}}},\"B\":{\"x\":1}";

        var none = OpenApiDocument.ExpandConfiguredMaps(
            schemas, [new ConfiguredMapPoint("A", "f")], new ConfiguredMapExpansion("e", []));

        Assert.Equal(
            "\"A\":{\"type\":\"object\",\"properties\":{\"f\":{\"description\":\"e\",\"properties\":{}}}},"
            + "\"B\":{\"x\":1}",
            none);
        Assert.Equal(schemas, OpenApiDocument.ExpandConfiguredMaps(schemas, [], Expansion));
    }

    [Fact(DisplayName = "expanding refuses missing schemas, points or expansion")]
    public void Expansion_refuses_nulls()
    {
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.ExpandConfiguredMaps(null!, [], Expansion));
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.ExpandConfiguredMaps("", null!, Expansion));
        Assert.Throws<ArgumentNullException>(() => OpenApiDocument.ExpandConfiguredMaps("", [], null!));
    }

    [Theory(DisplayName = "a value is in a set only as it is written, and a missing value is in none")]
    [InlineData(" A ", false)]
    [InlineData("b", false)]
    [InlineData("a", true)]
    [InlineData("B", true)]
    [InlineData("c", false)]
    [InlineData(null, false)]
    public void In_set_is_ordinal(string? value, bool expected) =>
        Assert.Equal(expected, ApiParamChecks.InSet(value, ["a", "B"]));

    [Theory(DisplayName = "the formats uuid, date and date-time are checked, any other format accepts nothing")]
    [InlineData("uuid", "7b3f2f0e-1111-4222-8333-444455556666", true)]
    [InlineData("uuid", "nope", false)]
    [InlineData("date", "2026-12-06", true)]
    [InlineData("date", "6th of never", false)]
    [InlineData("date-time", "2026-12-06T10:20:30Z", true)]
    [InlineData("date-time", "not a time", false)]
    [InlineData("email", "a@b.c", false)]
    [InlineData("uuid", null, false)]
    public void Formats_are_checked(string format, string? value, bool expected) =>
        Assert.Equal(expected, ApiParamChecks.IsFormat(value, format));

    [Fact(DisplayName = "a carried body is cut at the cap and says so; short, empty and missing ones whole")]
    public void A_body_is_carried_up_to_the_cap()
    {
        var cut = McpBodyPreview.Carried("abcdef", 3);
        var whole = McpBodyPreview.Carried("abc", 3);
        var missing = McpBodyPreview.Carried(null, 3);

        Assert.Equal(
            (true, 6, true, true, "abc"),
            (cut.Present, cut.Length, cut.PresentInText, cut.TruncatedInText, cut.Text.Value));
        Assert.Equal(
            (true, 3, true, false, "abc"),
            (whole.Present, whole.Length, whole.PresentInText, whole.TruncatedInText, whole.Text.Value));
        Assert.Equal(
            (false, 0, true, false),
            (missing.Present, missing.Length, missing.PresentInText, missing.TruncatedInText));
        Assert.True(missing.Text.IsPresent);
        Assert.Null(missing.Text.Value);
        Assert.Equal("", McpBodyPreview.Carried("", 3).Text.Value);
    }

    [Fact(DisplayName = "an announced body names its presence and length and carries no text")]
    public void A_body_is_announced()
    {
        var some = McpBodyPreview.Announced("abcd");
        var none = McpBodyPreview.Announced(null);

        Assert.Equal((true, 4, false, false), (some.Present, some.Length, some.PresentInText, some.TruncatedInText));
        Assert.False(some.Text.IsPresent);
        Assert.Equal((false, 0, false, false), (none.Present, none.Length, none.PresentInText, none.TruncatedInText));
        Assert.False(none.Text.IsPresent);
    }
}
