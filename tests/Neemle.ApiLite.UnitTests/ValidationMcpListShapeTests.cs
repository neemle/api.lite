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

    private static string[] Fields(string envelope)
    {
        using var document = JsonDocument.Parse(envelope);
        return [.. document.RootElement.GetProperty("errors").EnumerateArray()
            .Select(error => error.GetProperty("field").GetString()!)];
    }

    [Theory(DisplayName = "[SEC][UC-027] the field of a renamed member is the argument the client sent, else the first "
                          + "one listed")]
    [InlineData("""{"b":1,"c":2}""", "b")]
    [InlineData("""{"c":2}""", "c")]
    [InlineData("""{"b":null,"c":2}""", "c")]
    [InlineData("""{"c":null}""", "c")]
    [InlineData("""{"b":null,"c":null}""", "b")]
    [InlineData("{}", "b")]
    [InlineData("[]", "b")]
    public void A_renamed_field_is_the_argument_sent(string arguments, string name)
    {
        using var document = JsonDocument.Parse(arguments);
        var sink = Sink(("a", "c", "m"), ("a[1].x", "c", "m"), ("a.y", "c", "m"), ("ab", "c", "m"));

        var envelope = McpValidationEnvelope.WithErrors(
            Bound("m"), sink, document.RootElement, new[] { "a", "b", "c" });

        Assert.Equal(new[] { name, name + "[1].x", name + ".y", "ab" }, Fields(envelope));
    }

    [Fact(DisplayName = "[UC-027] two members that swap their names are renamed once each, and a row with no spelling "
                        + "keeps the member's name")]
    public void Swapped_names_are_applied_once()
    {
        using var document = JsonDocument.Parse("{}");

        var envelope = McpValidationEnvelope.WithErrors(
            Bound("m"), Sink(("a", "c", "m"), ("b", "c", "m"), ("z", "c", "m")), document.RootElement,
            new[] { "a", "b" }, new[] { "b", "a" }, new[] { "z" });

        Assert.Equal(new[] { "b", "a", "z" }, Fields(envelope));
    }

    [Fact(DisplayName = "[UC-027] errors or truncated of a host's own envelope are replaced, never written twice")]
    public void A_host_member_of_the_same_name_is_replaced() =>
        Assert.Equal(
            """{"kind":"v","errors":[{"field":"f","code":"c","message":"m"}]}""",
            McpValidationEnvelope.WithErrors(
                """{"errors":1,"kind":"v","truncated":true}""", Sink(("f", "c", "m"))));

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

                [McpTool("t.renamed", Description = "renamed", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["body.Name = title"])]
                public Task<Outcome<Done>> Renamed(Body body) => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));

                // An entry that gives a member its own name renames nothing.
                [McpTool("t.same", Description = "same", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["body.Name = name"])]
                public Task<Outcome<Done>> Same(Body body) => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));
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
        // Only the tool that renames a member hands the arguments over.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(
            code, @"__a,\s*new\s+string\s*\[\]\s*\{\s*""name"",\s*""title""\s*\}"));
        Assert.DoesNotMatch(@"""name"",\s*""name""", code);
    }

    [Theory(DisplayName = "[UC-027] the default wrapper is the first-error one, the same bytes as with no property")]
    [InlineData(null)]
    [InlineData("first")]
    public void The_default_wrapper_is_unchanged(string? errors)
    {
        var code = Wrapper(errors);

        Assert.Contains("GeneratedValidation.Validate(__body0)", code, Ordinal);
        // The first-error block as it was before list mode: the call, then its text as the tool error and in the
        // envelope.
        Assert.Matches(
            @"var\s+__verr0\s*=\s*[\w.:]*GeneratedValidation\s*\.\s*Validate\(\s*__body0\s*\)\s*;"
            + @"(\s*#pragma[^\r\n]*)?"
            + @"\s*if\s*\(\s*__verr0\s+is\s+not\s+null\s*\)\s*\{?\s*return\s+[\w.:]*ToolError\(\s*__id,\s*__verr0,"
            + @"\s*[\w.:]*BuildToolErrorEnvelope\(\s*[\w.:]*OutcomeErrorKind\.Validation,\s*__verr0\s*\)\s*\)\s*;",
            code);
        Assert.DoesNotContain("__vsink", code, Ordinal);
        Assert.Equal(Wrapper(null), code);
    }
}
