using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiPublishedSchemaTests
{
    private const string Map = "[Neemle.ApiLite.McpConfiguredMap] public System.Collections.Generic."
        + "IReadOnlyDictionary<string, object> Fields { get; set; }";

    private const string List = "System.Collections.Generic.List<M.Payload>";

    private const string Nested = "namespace M { public class Deep { " + Map + " } public class Payload { public "
        + "Deep Nest { get; set; } } }";

    private static string Taking(string name, string type) =>
        "namespace Host" + name + " { [Neemle.ApiLite.ApiController(\"\")] public class " + name + " { "
        + "[Neemle.ApiLite.Post(\"" + name + "\")] public System.Threading.Tasks.Task<Microsoft.AspNetCore.Http."
        + "IResult> Run(" + type + " body) => System.Threading.Tasks.Task.FromResult("
        + "Microsoft.AspNetCore.Http.Results.Ok()); } }";

    private static (Diagnostic[] Errors, Func<string, string> Constant) Generated(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Published", source, GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var run = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        var openApi = GeneratorCompileHarness.EmitAndLoad(run).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        return (
            [.. run.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)],
            name => (string)openApi.GetField(name)!.GetRawConstantValue()!);
    }

    private static string Points(Func<string, string> constant) => string.Join(",", OpenApiDocument
        .ConfiguredMapPoints([constant("ConfiguredMaps")]).Select(p => p.Schema + "." + p.Container));

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a container buried in a body type is refused whichever of its "
                          + "controllers is read first")]
    [InlineData("Bulk", List, "Single", "M.Payload")]
    [InlineData("Single", "M.Payload", "Bulk", List)]
    public void A_buried_container_is_refused_in_any_order(
        string first, string firstType, string second, string secondType)
    {
        var (errors, _) = Generated(Nested + Taking(first, firstType) + Taking(second, secondType));

        var only = Assert.Single(errors);
        Assert.Equal("APILITE017", only.Id);
        Assert.Contains("Payload.nest.fields", only.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a body type two controllers take is refused once")]
    public void A_refusal_two_controllers_state_is_reported_once()
    {
        var (errors, _) = Generated(
            Nested + Taking("Bulk", "M.Payload") + Taking("Single", "M.Payload"));

        Assert.Single(errors);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a container of the element type of a list or array body has its "
                          + "injection point and expands")]
    [InlineData("System.Collections.Generic.List<M.Item>")]
    [InlineData("M.Item[]")]
    public void A_container_of_an_element_type_expands(string type)
    {
        var (errors, constant) = Generated(
            "namespace M { public class Item { " + Map + " } }" + Taking("Bulk", type));
        var points = OpenApiDocument.ConfiguredMapPoints([constant("ConfiguredMaps")]);
        var expansion = new ConfiguredMapExpansion(
            "Known keys", [new("Item", [new("size", "\"type\":\"integer\"", "Size", false)])]);

        var expanded = OpenApiDocument.ExpandConfiguredMaps(constant("Schemas"), points, expansion);

        Assert.Empty(errors);
        Assert.Equal("Item.fields", Points(constant));
        using var parsed = JsonDocument.Parse("{" + expanded + "}");
        var fields = parsed.RootElement.GetProperty("Item").GetProperty("properties").GetProperty("fields");
        Assert.Equal("Known keys", fields.GetProperty("description").GetString());
        Assert.Equal("Item", fields.GetProperty("anyOf")[0].GetProperty("title").GetString());
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a container of a type a list body holds below its element has its "
                        + "injection point")]
    public void A_container_below_an_element_type_has_its_point()
    {
        var (errors, constant) = Generated(Nested + Taking("Bulk", List));

        Assert.Empty(errors);
        Assert.Equal("Deep.fields", Points(constant));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a misdeclared member of a referenced type is written from its "
                        + "declared type")]
    public void A_misdeclared_member_of_a_referenced_type_is_kept()
    {
        var (errors, constant) = Generated(
            "namespace M { public class Item { [Neemle.ApiLite.McpConfiguredMap] public string Text { get; set; } "
            + "[Neemle.ApiLite.McpSchemaProse(\"x\")] " + Map + " } }"
            + Taking("Bulk", "System.Collections.Generic.List<M.Item>"));

        Assert.Empty(errors);
        Assert.Equal("", Points(constant));
        Assert.Equal(
            "\"Item\":{\"type\":\"object\",\"properties\":{\"text\":{\"type\":\"string\"},"
            + "\"fields\":{\"type\":\"object\",\"additionalProperties\":{}}}}",
            constant("Schemas"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a misdeclared member of a body type is refused and written from "
                          + "its declared type")]
    [InlineData(
        "[Neemle.ApiLite.McpConfiguredMap] public string Text { get; set; }", "string-keyed map",
        "text", "{\"type\":\"string\"}")]
    [InlineData(
        "[Neemle.ApiLite.McpSchemaProse(\"x\")] " + Map, "McpSchemaProse",
        "fields", "{\"type\":\"object\",\"additionalProperties\":{}}")]
    public void A_misdeclared_member_of_a_body_type_is_refused(
        string member, string reason, string name, string declared)
    {
        var (errors, constant) = Generated("namespace M { public class Item { " + member + " } }"
            + Taking("One", "M.Item"));

        Assert.Contains(reason, Assert.Single(errors).GetMessage(), StringComparison.Ordinal);
        using var parsed = JsonDocument.Parse("{" + constant("Schemas") + "}");
        Assert.Equal(
            declared, parsed.RootElement.GetProperty("Item").GetProperty("properties").GetProperty(name).GetRawText());
    }
}
