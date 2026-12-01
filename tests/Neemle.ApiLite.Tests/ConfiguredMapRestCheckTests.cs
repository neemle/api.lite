using System.Text.Json;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ConfiguredMapRestCheckTests
{
    [Fact(DisplayName = "a REST body's configured map refuses a non-scalar value with the refusal the MCP check gives the same value")]
    public void A_non_scalar_value_is_refused_with_the_mcp_refusal()
    {
        var map = Map("""{"color":["red"],"weight":1.5}""");

        var body = McpArgumentValidation.ConfiguredMapBody("fields", map, false, false);

        Assert.NotNull(body);
        Assert.Equal(
            McpArgumentValidation.MapValueRefusal(["'fields.color' is an array"]),
            JsonDocument.Parse(body!).RootElement.GetProperty("error").GetString());
    }

    [Fact(DisplayName = "a REST body's configured map admits scalars, null, an absent map, and the arrays and objects its marker opts into")]
    public void Admitted_values_pass()
    {
        Assert.Null(McpArgumentValidation.ConfiguredMapBody("fields", Map("""{"a":"x","b":2,"c":true,"d":null}"""), false, false));
        Assert.Null(McpArgumentValidation.ConfiguredMapBody<object?>("fields", null, false, false));
        Assert.Null(McpArgumentValidation.ConfiguredMapBody("fields", Map("""{"tags":["x","y"]}"""), true, false));
        Assert.Null(McpArgumentValidation.ConfiguredMapBody("fields", Map("""{"place":{"lat":1,"name":"n"}}"""), false, true));
        Assert.NotNull(McpArgumentValidation.ConfiguredMapBody("fields", Map("""{"tags":["x",1]}"""), true, false));
    }

    [Fact(DisplayName = "the generated REST endpoint checks every configured map of its body after the body is read and before the action runs")]
    public void The_endpoint_checks_the_map_before_the_action()
    {
        var code = Endpoints();

        var flat = Layout.Squash(code);
        var read = flat.IndexOf(Layout.Squash("JsonLiteHttp.ReadBodyAsync"), StringComparison.Ordinal);
        var check = flat.IndexOf(
            Layout.Squash("global::Neemle.ApiLite.McpArgumentValidation.ConfiguredMapBody(\"fields\", dto.Fields, true, false) is { } __mapRefusal0"),
            StringComparison.Ordinal);
        var action = flat.IndexOf(Layout.Squash("__c.Create("), StringComparison.Ordinal);
        Assert.True(read >= 0 && check > read && action > check, code);
        Assert.Equal(1, flat.Split("ConfiguredMapBody(").Length - 1);
    }

    private static IReadOnlyDictionary<string, object?> Map(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!
            .ToDictionary(x => x.Key, x => (object?)x.Value);

    private const string Source = """
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace MapProbe;

        [ApiController(Versioned = true)]
        public class ProbeController
        {
            [Post("things")]
            public System.Threading.Tasks.Task<IResult> Create([CurrentUser] System.Guid userId, Payload dto) =>
                System.Threading.Tasks.Task.FromResult(Results.Ok());
        }

        public sealed class Payload
        {
            public string? Title { get; set; }

            [McpConfiguredMap(AllowsStringArrayValues = true)]
            public System.Collections.Generic.IReadOnlyDictionary<string, object?>? Fields { get; set; }
        }

        public partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext
        {
        }
        """;

    private static string Endpoints()
    {
        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(
                CSharpCompilation.Create(
                    "MapProbe", [CSharpSyntaxTree.ParseText(Source)], EndpointRuntimeHarness.References(),
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)),
                out var output, out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        return string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal))
            .Select(t => t.ToString()));
    }
}
