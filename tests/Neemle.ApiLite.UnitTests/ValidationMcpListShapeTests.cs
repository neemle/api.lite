using System.Text.Json;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-129 (APIL-72 L28): the list-mode tool error envelope, and what the wrapper emits for it.
[Trait("Layer", "Unit")]
public sealed class ValidationMcpListShapeTests
{
    private static ValidationErrorSink Sink(params (string Field, string Code, string Message)[] errors)
    {
        var sink = new ValidationErrorSink();
        foreach (var (field, code, message) in errors) sink.Add(field, code, message);
        return sink;
    }

    private static string Bound(string message) => McpWire.BuildToolErrorEnvelope(OutcomeErrorKind.Validation, message);

    [Fact(DisplayName = "[UC-027] the envelope keeps its properties and gains every error in order")]
    public void The_errors_are_added()
    {
        var envelope = McpValidationEnvelope.WithErrors(
            Bound("first"), Sink(("a", "required", "first"), ("b[1].c", "check", "second")));

        Assert.Equal(
            """{"schemaVersion":1,"type":"tool_error","kind":"validation","message":"first","errors":["""
            + """{"field":"a","code":"required","message":"first"},"""
            + """{"field":"b[1].c","code":"check","message":"second"}]}""",
            envelope);
    }

    [Fact(DisplayName = "[SEC][UC-027] truncated is added only when an error was dropped")]
    public void A_truncated_sink_says_so()
    {
        var sink = new ValidationErrorSink();
        for (var i = 0; i < ValidationErrorSink.Cap; i++) sink.Add("f", "c", "m");
        Assert.DoesNotContain("truncated", McpValidationEnvelope.WithErrors(Bound("m"), sink), Ordinal);

        sink.Add("f", "c", "m");

        Assert.EndsWith(""","truncated":true}""", McpValidationEnvelope.WithErrors(Bound("m"), sink), Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-027] markup, a quote and a lone surrogate are written as JSON text, never thrown")]
    public void Hostile_texts_are_escaped()
    {
        const string hostile = "<b>\"no\"</b> \ud800";

        using var document = JsonDocument.Parse(
            McpValidationEnvelope.WithErrors(Bound(hostile), Sink(("f", "check", hostile))));

        var error = document.RootElement.GetProperty("errors")[0];
        Assert.Equal("<b>\"no\"</b> \ufffd", error.GetProperty("message").GetString());
        Assert.Equal("<b>\"no\"</b> \ufffd", document.RootElement.GetProperty("message").GetString());
    }

    [Theory(DisplayName = "[UC-027] an envelope that is not a JSON object is returned as it is")]
    [InlineData("plain text")]
    [InlineData("[1]")]
    [InlineData("\"x\"")]
    public void Another_envelope_is_unchanged(string envelope) =>
        Assert.Equal(envelope, McpValidationEnvelope.WithErrors(envelope, Sink(("f", "c", "m"))));

    private const string Source = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Shape
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public sealed record Body([property: Required] string? Name = null);

            [ApiController("shape")]
            public sealed class ShapeController
            {
                [McpTool("t.body", Description = "body", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Keep(Body body) => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));
            }

            [McpToolHost]
            public partial class ShapeMcp : McpHost;
        }
        """;

    private static string Wrapper(string? errors)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (errors is not null) values["build_property.ApiLiteValidationErrors"] = errors;
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Shape", Source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false),
            new BuildProperties(values), new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        GeneratorCompileHarness.EmitAndLoad(run);
        return run.Text("ApiLite.McpTools.g.cs");
    }

    [Fact(DisplayName = "[UC-027] the list wrapper collects in the place of Validate and adds the errors to the "
                        + "envelope")]
    public void The_list_wrapper_collects()
    {
        var code = Wrapper("list");

        Assert.Contains("new global::Neemle.ApiLite.ValidationErrorSink()", code, Ordinal);
        Assert.Contains("GeneratedValidation.Collect(__body0, __vsink0)", code, Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpValidationEnvelope.WithErrors(", code, Ordinal);
        Assert.DoesNotContain("GeneratedValidation.Validate(", code, Ordinal);
    }

    [Theory(DisplayName = "[UC-027] the default wrapper is the first-error one, the same bytes as with no property")]
    [InlineData(null)]
    [InlineData("first")]
    public void The_default_wrapper_is_unchanged(string? errors)
    {
        var code = Wrapper(errors);

        Assert.Contains("GeneratedValidation.Validate(__body0)", code, Ordinal);
        Assert.DoesNotContain("__vsink", code, Ordinal);
        Assert.Equal(Wrapper(null), code);
    }
}
