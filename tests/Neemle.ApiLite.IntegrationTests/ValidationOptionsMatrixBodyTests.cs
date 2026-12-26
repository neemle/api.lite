using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-154 (APIL-72 L28b): ApiLiteValidationErrors first|list crossed with ApiLitePublishValidation false|true, on REST
// and MCP, all compiled from one source. The goldens of the first/false cell are in ValidationOptionsMatrixGoldenTests.
[Trait("Layer", "Integration")]
public sealed class ValidationOptionsMatrixBodyTests
{
    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Matrix
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Line([property: Required] string? Sku = null);

            public sealed record Form(
                [property: Required, MaxLength(3)] string? Name = null,
                [property: MinLength(2)] string? Code = null,
                [property: Email] string? Mail = null,
                [property: Pattern("^x+$")] string? Tag = null,
                [property: Minimum(1), Maximum(10)] int? Count = null,
                [property: OneOf("a", "b")] string? Kind = null,
                [property: Url] string? Site = null,
                [property: MinItems(1), MaxItems(2), Valid] List<Line>? Lines = null);

            // Read by the ApiLiteJson=stj row only.
            [System.Text.Json.Serialization.JsonSerializable(typeof(Form))]
            [System.Text.Json.Serialization.JsonSerializable(typeof(Done))]
            // The generator reads a context's naming from this attribute, so it states what the options below do.
            [System.Text.Json.Serialization.JsonSourceGenerationOptions(
                PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
            public sealed class MatrixJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                private static readonly System.Text.Json.JsonSerializerOptions Options = new()
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                };

                public static MatrixJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) =>
                    Options.GetTypeInfo(type);

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Form> Form =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Form>)Options.GetTypeInfo(typeof(Form));

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Done> Done =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Done>)Options.GetTypeInfo(typeof(Done));
            }

            [ApiController("matrix")]
            public sealed class MatrixController
            {
                [Post("form")]
                [McpTool("m.form", Description = "form", Mask = "Refused", View = typeof(DoneView),
                    Serialized = typeof(MatrixJson))]
                public Task<Outcome<Done>> Keep(Form body) => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));
            }

            [McpToolHost]
            public partial class MatrixMcp : McpHost;
        }
        """;

    private const string Valid =
        """{"name":"ab","code":"ab","mail":"a@b.co","tag":"x","count":5,"kind":"a" """
        + ""","site":"https://example.com","lines":[{"sku":"s"}]}""";

    private const string Broken =
        """{"name":"abcd","code":"c","mail":"nobody","tag":"y","count":11,"kind":"z","site":"x" """
        + ""","lines":[{},{}]}""";

    // What Broken breaks, in declaration order: the list both surfaces answer in a list cell.
    private static readonly string[] BrokenRules =
    [
        "name|maxLength", "code|minLength", "mail|email", "tag|pattern", "count|maximum", "kind|oneOf", "site|url",
        "lines[0].sku|required", "lines[1].sku|required",
    ];

    private static readonly (string Errors, string Publish)[] Cells =
        [("first", "false"), ("first", "true"), ("list", "false"), ("list", "true")];

    // The three keywords publication gates, and those of the newer attributes.
    private static readonly (string Member, string Keyword)[] Gated =
        [("name", "maxLength"), ("code", "minLength"), ("mail", "format")];

    private static readonly (string Member, string Keyword)[] Newer =
    [
        ("tag", "pattern"), ("tag", "maxLength"), ("count", "minimum"), ("count", "maximum"), ("kind", "enum"),
        ("site", "format"), ("lines", "minItems"), ("lines", "maxItems"),
    ];

    private static readonly Dictionary<(string, string, string), Lazy<Assembly>> Built =
        Cells.Select(cell => (cell.Errors, cell.Publish, Json: "jsonlite"))
            .Append((Errors: "list", Publish: "true", Json: "stj"))
            .ToDictionary(key => (key.Errors, key.Publish, key.Json),
                key => new Lazy<Assembly>(() => Load(key.Errors, key.Publish, key.Json)));

    private static Assembly Cell(string errors, string publish, string json = "jsonlite") =>
        Built[(errors, publish, json)].Value;

    private static Assembly Load(string errors, string publish, string json)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Matrix", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = errors,
                ["build_property.ApiLitePublishValidation"] = publish,
                ["build_property.ApiLiteJson"] = json,
            }),
            new ApiGenerator(), new ValidationGenerator(), new McpToolGenerator(), new OpenApiGenerator(),
            new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static async Task<(int Status, string Text)> Post(Assembly assembly, string body)
    {
        await using var services = BaseServices(Guid.NewGuid().ToString()).BuildServiceProvider();
        var endpoint = Endpoints(assembly, services).Single(e => e.RoutePattern.RawText == "/api/v1/matrix/form");
        var answer = await InvokeAsync(endpoint, services, new Dictionary<string, string>(), context =>
        {
            context.Request.Method = "POST";
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
        return (answer.StatusCode, answer.Text);
    }

    // A refused tools/call: its text and its envelope.
    private static async Task<(bool Refused, string Text, JsonElement Structured)> Call(
        Assembly assembly, string arguments)
    {
        await using var services = BaseServices(null).BuildServiceProvider();
        var host = Activator.CreateInstance(assembly.GetType("Matrix.MatrixMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var user = Guid.Parse("66666666-6666-6666-6666-666666666666");
        var answer = await (Task<string>)dispatch.Invoke(
            host, ["m.form", services, new McpCaller(user.ToString()), "1", user, parsed.RootElement])!;
        using var document = JsonDocument.Parse(answer);
        var result = document.RootElement.GetProperty("result");
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString()!,
            result.TryGetProperty("structuredContent", out var structured) ? structured.Clone() : default);
    }

    // The errors member as it is written, null where there is none; one that is there is an array and not empty.
    private static string? Errors(JsonElement answer)
    {
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("errors", out var errors)) return null;
        Assert.Equal(JsonValueKind.Array, errors.ValueKind);
        Assert.NotEqual(0, errors.GetArrayLength());
        return errors.GetRawText();
    }

    private static string[] FieldsAndCodes(JsonElement answer) =>
    [
        .. answer.GetProperty("errors").EnumerateArray()
            .Select(e => e.GetProperty("field").GetString() + "|" + e.GetProperty("code").GetString()),
    ];

    private static (string Error, string? Errors) Refusal(string text)
    {
        using var document = JsonDocument.Parse(text);
        return (document.RootElement.GetProperty("error").GetString()!, Errors(document.RootElement));
    }

    private static JsonElement DocumentForm(Assembly assembly)
    {
        var fragments = assembly.GetTypes().Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        string Constant(string name) => (string)fragments.GetField(name)!.GetRawConstantValue()!;
        using var document = JsonDocument.Parse(OpenApiDocument.Compose(
            new OpenApiInfo("t", "1"), Constant("Paths"), Constant("Schemas"), []));
        return document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("Form").Clone();
    }

    private static JsonElement ListedInput(Assembly assembly)
    {
        var catalogue = (IReadOnlyList<McpToolSpec>)assembly.GetType("Matrix.MatrixMcp")!
            .GetMethod("GeneratedCatalogue", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        using var document = JsonDocument.Parse(
            McpToolsListJson.Render(catalogue, new Dictionary<string, string>(StringComparer.Ordinal)));
        return document.RootElement.GetProperty("tools")[0].GetProperty("inputSchema").Clone();
    }

    private static bool Requires(JsonElement schema, string member) =>
        schema.TryGetProperty("required", out var required)
        && required.EnumerateArray().Any(name => name.GetString() == member);

    [Theory(DisplayName = "[SEC][UC-026][UC-027] every cell refuses with the same text on both surfaces, and only a "
                          + "list cell carries the errors array")]
    [InlineData("{}", "Name is required")]
    [InlineData("""{"name":"abcd"}""", "Name must be at most 3 characters")]
    [InlineData("""{"name":"n","code":"c"}""", "Code must be at least 2 characters")]
    [InlineData("""{"name":"n","code":"ab","mail":"nobody"}""", "Mail must be a valid email")]
    [InlineData("""{"name":"n","code":"ab","count":11}""", "Count must be at most 10")]
    [InlineData(Broken, "Name must be at most 3 characters")]
    public async Task Publication_never_changes_enforcement(string body, string text)
    {
        foreach (var (errors, publish) in Cells)
        {
            var rest = await Post(Cell(errors, publish), body);
            var tool = await Call(Cell(errors, publish), body);

            Assert.Equal(400, rest.Status);
            Assert.Equal(text, Refusal(rest.Text).Error);
            Assert.Equal((true, text), (tool.Refused, tool.Text));
            Assert.Equal(errors == "list", Refusal(rest.Text).Errors is not null);
            Assert.Equal(errors == "list", Errors(tool.Structured) is not null);
        }
    }

    [Fact(DisplayName = "[SEC][UC-027] the two list cells list the same errors, published or not")]
    public async Task Publication_never_changes_the_list()
    {
        var rest = await Post(Cell("list", "false"), Broken);
        var tool = await Call(Cell("list", "false"), Broken);

        Assert.Equal("Name must be at most 3 characters", tool.Text);
        Assert.Contains("lines[1].sku", rest.Text, StringComparison.Ordinal);
        Assert.Contains("lines[1].sku", Errors(tool.Structured), StringComparison.Ordinal);
        using var answered = JsonDocument.Parse(rest.Text);
        Assert.Equal(BrokenRules, FieldsAndCodes(answered.RootElement));
        Assert.Equal(BrokenRules, FieldsAndCodes(tool.Structured));
        Assert.Equal(rest, await Post(Cell("list", "true"), Broken));
        Assert.Equal(Errors(tool.Structured), Errors((await Call(Cell("list", "true"), Broken)).Structured));
    }

    [Fact(DisplayName = "[UC-026][UC-027] a valid body runs the action in every cell")]
    public async Task A_valid_body_runs()
    {
        foreach (var (errors, publish) in Cells)
        {
            var rest = await Post(Cell(errors, publish), Valid);
            var tool = await Call(Cell(errors, publish), Valid);

            Assert.Equal(200, rest.Status);
            Assert.Contains("ran", rest.Text, StringComparison.Ordinal);
            Assert.Equal((false, "ran"), (tool.Refused, tool.Text));
        }
    }

    [Fact(DisplayName = "[SEC][UC-026] the three gated keywords are stated only where publication is on, the newer "
                        + "ones in every cell")]
    public void The_schemas_follow_publication()
    {
        foreach (var (errors, publish) in Cells)
        {
            var assembly = Cell(errors, publish);
            var (form, input) = (DocumentForm(assembly), ListedInput(assembly));
            // [Required] is stated by the document whatever publication says, and never by tools/list.
            Assert.True(Requires(form, "name"));
            Assert.False(Requires(input, "name"));
            foreach (var properties in new[] { form.GetProperty("properties"), input.GetProperty("properties") })
            {
                foreach (var (member, keyword) in Gated)
                    Assert.Equal(publish == "true", properties.GetProperty(member).TryGetProperty(keyword, out _));
                foreach (var (member, keyword) in Newer)
                    Assert.True(properties.GetProperty(member).TryGetProperty(keyword, out _), member + " " + keyword);
            }
        }
    }

    [Fact(DisplayName = "[SEC][UC-027] ApiLiteJson=stj answers REST with the same refusal text and errors array")]
    public async Task The_context_path_answers_the_same()
    {
        var context = Cell("list", "true", "stj");

        Assert.Equal(200, (await Post(context, Valid)).Status);
        var refused = await Post(context, Broken);
        Assert.Equal(400, refused.Status);
        Assert.Equal(await Post(Cell("list", "true"), Broken), refused);
    }
}
