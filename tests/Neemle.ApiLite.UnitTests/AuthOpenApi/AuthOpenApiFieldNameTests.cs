using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiFieldNameTests
{
    private const string Source = """
        namespace F
        {
            public class Acronym
            {
                [Required(ErrorMessage = "{Field} is needed")] public string URL { get; set; } = "";
            }
            public class Snake
            {
                [Required(ErrorMessage = "{Field} is needed")] public string My_value { get; set; } = "";
            }
            public class Named
            {
                [Required(ErrorMessage = "{Field} is needed"), JsonPropertyName("custom")]
                public string Renamed { get; set; } = "";
            }
            public class Same { [Required(ErrorMessage = "{Field} is needed")] public string Title { get; set; } = ""; }
            public class Plain { [Required(ErrorMessage = "{Name} is needed")] public string URL { get; set; } = ""; }
            public class Fixed { [Required] public string URL { get; set; } = ""; }
            public class Hidden
            {
                [Required(ErrorMessage = "{Field} is needed")] public string URL { get; set; } = "";
                [JsonIgnore, Required(ErrorMessage = "{Field} is needed")] public string Skipped { get; set; } = "";
            }
            [ApiController("")]
            public class C
            {
                [Post("a")] public Task<IResult> A(Acronym body) => Task.FromResult(Results.Ok());
                [Post("s")] public Task<IResult> S(Snake body) => Task.FromResult(Results.Ok());
                [Post("n")] public Task<IResult> N(Named body) => Task.FromResult(Results.Ok());
                [Post("t")] public Task<IResult> T(Same body) => Task.FromResult(Results.Ok());
                [Post("p")] public Task<IResult> P(Plain body) => Task.FromResult(Results.Ok());
                [Post("f")] public Task<IResult> X(Fixed body) => Task.FromResult(Results.Ok());
                [Post("h")] public Task<IResult> H(Hidden body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private static string Refusal(string name) => "{\"error\":\"" + name + " is needed\"}";

    private static string Validators(string source, bool stj = false) =>
        AuthOpenApiRuntime.Generate(source, stj).Text("ApiLite.Validators.g.cs");

    private static string[] Methods(string text) =>
        [.. Regex.Matches(text, @"static string\? (?<m>Validate\w*)\(global::F\.(?<t>\w+) d\)")
            .Select(m => m.Groups["t"].Value + "." + m.Groups["m"].Value)];

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] a type whose {Field} rule has a REST name other than the camel-cased "
                        + "member also gets ValidateRest; every other type keeps its one Validate")]
    public void Only_a_differing_field_name_writes_a_second_validator()
    {
        var text = Validators(Source);

        Assert.Equal(
            ["Acronym.Validate", "Acronym.ValidateRest", "Snake.Validate", "Named.Validate", "Named.ValidateRest",
                "Same.Validate", "Plain.Validate", "Fixed.Validate", "Hidden.Validate", "Hidden.ValidateRest"],
            Methods(text));
        Assert.Contains("uRL is needed", text);
        Assert.Contains("url is needed", text);
        Assert.Contains("renamed is needed", text);
        Assert.Contains("custom is needed", text);
        Assert.Contains("skipped is needed", text);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D10] a REST request names the member with the name the server reads, and "
                          + "{Name} and the default texts keep the member name")]
    [InlineData("a", "{\"error\":\"url is needed\"}")]
    [InlineData("s", "{\"error\":\"my_value is needed\"}")]
    [InlineData("n", "{\"error\":\"custom is needed\"}")]
    [InlineData("t", "{\"error\":\"title is needed\"}")]
    [InlineData("p", "{\"error\":\"URL is needed\"}")]
    [InlineData("f", "{\"error\":\"URL is required\"}")]
    public async Task A_rest_message_uses_the_codec_name(string route, string answer)
    {
        var assembly = AuthOpenApiRuntime.Build(Source);

        Assert.Equal((400, answer), await AuthOpenApiRuntime.Call(assembly, route, "POST", "{}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] under stj with the web defaults the REST name of a member the "
                        + "camel-casing leaves alone equals the validator's, so one Validate serves and the endpoint "
                        + "builds")]
    public async Task Under_stj_with_web_defaults_one_validator_serves()
    {
        const string Context = "namespace F { [JsonSerializable(typeof(Acronym))] [JsonSerializable(typeof(Same))] "
            + "[JsonSerializable(typeof(Snake))] [JsonSerializable(typeof(Named))] [JsonSerializable(typeof(Plain))] "
            + "[JsonSerializable(typeof(Fixed))] [JsonSerializable(typeof(Hidden))] "
            + "[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)] "
            + "public partial class Wire : JsonSerializerContext { } }";
        var assembly = AuthOpenApiRuntime.Build(Source + Context, stj: true);

        Assert.Equal((400, Refusal("title")), await AuthOpenApiRuntime.Call(assembly, "t", "POST", "{}"));
        Assert.Equal((400, Refusal("url")), await AuthOpenApiRuntime.Call(assembly, "a", "POST", "{}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] a member the codec leaves out has no REST name: its message keeps "
                        + "the camel-cased member name")]
    public async Task A_member_the_codec_leaves_out_keeps_the_camel_name()
    {
        var assembly = AuthOpenApiRuntime.Build(Source);

        Assert.Equal(
            (400, Refusal("skipped")), await AuthOpenApiRuntime.Call(assembly, "h", "POST", "{\"url\":\"u\"}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] the codec's naming setting decides the REST name: as declared "
                        + "keeps URL")]
    public async Task The_naming_setting_decides_the_rest_name()
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var assembly = AuthOpenApiRuntime.Build(Source, properties: properties);

        Assert.Equal((400, Refusal("URL")), await AuthOpenApiRuntime.Call(assembly, "a", "POST", "{}"));
        Assert.Equal((400, Refusal("My_value")), await AuthOpenApiRuntime.Call(assembly, "s", "POST", "{}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] under stj the REST name is the one of the context")]
    public async Task Under_stj_the_name_is_the_one_of_the_context()
    {
        const string Context = "namespace F { [JsonSerializable(typeof(Acronym))] [JsonSerializable(typeof(Snake))] "
            + "[JsonSerializable(typeof(Named))] [JsonSerializable(typeof(Same))] [JsonSerializable(typeof(Plain))] "
            + "[JsonSerializable(typeof(Fixed))] [JsonSerializable(typeof(Hidden))] "
            + "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)] "
            + "public partial class Wire : JsonSerializerContext { } }";
        var assembly = AuthOpenApiRuntime.Build(Source + Context, stj: true);

        Assert.Equal((400, Refusal("url")), await AuthOpenApiRuntime.Call(assembly, "a", "POST", "{}"));
        Assert.Equal((400, Refusal("my_value")), await AuthOpenApiRuntime.Call(assembly, "s", "POST", "{}"));
        Assert.Equal((400, Refusal("custom")), await AuthOpenApiRuntime.Call(assembly, "n", "POST", "{}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D10] an MCP tool keeps the camel-cased member name: its body is checked by "
                        + "Validate, never by ValidateRest")]
    public void An_mcp_tool_keeps_the_member_name()
    {
        const string Tool = """
            namespace F
            {
                public sealed record Lead([property: Required(ErrorMessage = "{Field} is needed")] string URL);
                public sealed class Thing { public string Seen { get; set; } = ""; }
                public static class ThingView { public static string Render(Thing thing) => thing.Seen; }
                [JsonSerializable(typeof(Thing))] public sealed class ThingJson { }
                public sealed class ProbeTools
                {
                    [McpTool("probe.create", Description = "d", Mask = "Thing not found or access denied",
                        View = typeof(ThingView), Serialized = typeof(ThingJson))]
                    public Task<Outcome<Thing>> Create(Lead body) =>
                        Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = body.URL }));
                }
                [McpToolHost] public partial class ProbeHost { public ProbeHost() { } }
            }
            """;
        var compilation = GeneratorCompileHarness.Compile(
            "McpField", AuthOpenApiRuntime.Usings + Source + Tool, GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(
            compilation, new Generator.McpToolGenerator(), new Generator.ValidationGenerator());

        var wrapper = string.Concat(run.Output.SyntaxTrees.Where(t =>
            t.FilePath.EndsWith("ApiLite.McpTools.g.cs", StringComparison.Ordinal)));
        Assert.True(wrapper.Length > 0, string.Join("|", run.Diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Contains("GeneratedValidation.Validate(", wrapper);
        Assert.DoesNotContain("ValidateRest", wrapper);
        var validators = GeneratorCompileHarness.Flat(run.Text("ApiLite.Validators.g.cs"));
        Assert.Contains("ValidateRest(global::F.Lead d)", validators);
    }
}
