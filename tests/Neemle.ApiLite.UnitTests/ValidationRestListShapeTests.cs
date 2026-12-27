using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-127 (APIL-72 L27): the list-mode answer of a REST body, its bytes, and what the endpoint emits for it.
[Trait("Layer", "Unit")]
public sealed class ValidationRestListShapeTests
{
    private static ValidationErrorSink Sink(params (string Field, string Code, string Message)[] errors)
    {
        var sink = new ValidationErrorSink();
        foreach (var (field, code, message) in errors) sink.Add(field, code, message);
        return sink;
    }

    [Fact(DisplayName = "[UC-027] the answer holds the first message as error, then every error in order")]
    public void The_answer_lists_every_error()
    {
        var body = Neemle.ApiLite.ValidationResponse.ErrorsBody(
            Sink(("a", "required", "A is required"), ("b[1].c", "check", "no")));

        Assert.Equal(
            """{"error":"A is required","errors":[{"field":"a","code":"required","message":"A is required"},"""
            + """{"field":"b[1].c","code":"check","message":"no"}]}""",
            body);
    }

    [Fact(DisplayName = "[SEC][UC-027] truncated is written only when an error was dropped")]
    public void A_truncated_sink_says_so()
    {
        var sink = new ValidationErrorSink();
        for (var i = 0; i < ValidationErrorSink.Cap; i++) sink.Add("f", "c", "m");
        Assert.DoesNotContain("truncated", Neemle.ApiLite.ValidationResponse.ErrorsBody(sink), Ordinal);

        sink.Add("f", "c", "m");
        var body = Neemle.ApiLite.ValidationResponse.ErrorsBody(sink);

        Assert.EndsWith("""],"truncated":true}""", body, Ordinal);
        using var document = JsonDocument.Parse(body);
        Assert.Equal(100, document.RootElement.GetProperty("errors").GetArrayLength());
    }

    [Fact(DisplayName = "[SEC][UC-027] field, code and message are escaped as ErrorBody escapes a message")]
    public void Texts_are_escaped_like_the_first_error_body()
    {
        // Held here and not in attribute arguments, which cannot carry a lone surrogate.
        string[] texts =
        [
            "say \"hi\" \\ twice", "line\nbreak\u0001", "pair \ud83d\ude00", "lone \ud800 high", "lone \udc00 low",
            "ends high \ud800",
        ];

        foreach (var text in texts)
        {
            var escaped = Neemle.ApiLite.ValidationResponse.ErrorBody(text);
            var value = escaped["{\"error\":".Length..^1];

            Assert.Equal(
                "{\"error\":" + value + ",\"errors\":[{\"field\":" + value + ",\"code\":" + value
                + ",\"message\":" + value + "}]}",
                Neemle.ApiLite.ValidationResponse.ErrorsBody(Sink((text, text, text))));
        }
    }

    [Fact(DisplayName = "[SEC][UC-027] a configured-map key that is a lone surrogate answers a JSON body")]
    public void A_lone_surrogate_key_is_written_as_the_replacement_character()
    {
        var value = JsonDocument.Parse("""["x"]""").RootElement;

        var body = McpArgumentValidation.ConfiguredMapBody(
            "fields", new Dictionary<string, object?> { ["\ud800"] = value }, false, false);

        using var document = JsonDocument.Parse(body!);
        Assert.Contains("fields.\ufffd", document.RootElement.GetProperty("error").GetString(), Ordinal);
    }

    private const string Source = """
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Shape;

        public sealed class Body
        {
            [Required] public string? Name { get; set; }
        }

        public sealed class Renamed
        {
            [Required, JsonPropertyName("custom")] public string? Name { get; set; }
        }

        [ApiController("shape")]
        public sealed class ShapeController
        {
            [Post("body")] public Task<Outcome<int>> Keep(Body body) => Task.FromResult(Outcome<int>.Ok(1));

            [Post("renamed")] public Task<Outcome<int>> Other(Renamed body) => Task.FromResult(Outcome<int>.Ok(1));
        }
        """;

    private static string Endpoints(string? errors)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (errors is not null) values["build_property.ApiLiteValidationErrors"] = errors;
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Shape", Source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false),
            new BuildProperties(values), new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        GeneratorCompileHarness.EmitAndLoad(run);
        return run.Text(EndpointRuntimeHarness.EndpointsFile);
    }

    [Fact(DisplayName = "[UC-027] list mode collects in the place of Validate, with the REST names")]
    public void The_list_endpoint_collects()
    {
        var code = Endpoints("list");

        Assert.Contains("new global::Neemle.ApiLite.ValidationErrorSink()", code, Ordinal);
        Assert.Contains("GeneratedValidation.Collect(body, __vsink)", code, Ordinal);
        Assert.Contains("GeneratedValidation.CollectRest(body, __vsink)", code, Ordinal);
        Assert.Contains("global::Neemle.ApiLite.ValidationResponse.ErrorsBody(__vsink)", code, Ordinal);
        Assert.DoesNotContain("__verr", code, Ordinal);
        Assert.DoesNotContain("GeneratedValidation.Validate", code, Ordinal);
    }

    [Theory(DisplayName = "[UC-027] the default mode emits the first-error endpoint, the same bytes as with no property")]
    [InlineData(null)]
    [InlineData("first")]
    public void The_default_endpoint_is_unchanged(string? errors)
    {
        var code = Endpoints(errors);

        Assert.Contains("global::Neemle.ApiLite.ValidationResponse.ErrorBody(__verr)", code, Ordinal);
        Assert.DoesNotContain("__vsink", code, Ordinal);
        Assert.Equal(Endpoints(null), code);
    }
}
