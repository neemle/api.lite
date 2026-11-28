using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class BodyContentTypeGuardTests
{
    [Fact(DisplayName = "the generated body binder REFUSES a non-JSON content type before it reads, so the caller's mistake answers 400 instead of escaping as a 500")]
    public void The_binder_refuses_a_non_json_content_type_before_reading()
    {
        var code = EmittedCode("""[Post("things")]""", "Create([CurrentUser] System.Guid userId, BodyProbe.Payload dto)");

        Assert.Contains(Guard, code, StringComparison.Ordinal);
        Assert.Contains("""{\"error\":\"request body must be JSON\"}""", code, StringComparison.Ordinal);

        var guard = code.IndexOf(Guard, StringComparison.Ordinal);
        var read = code.IndexOf("JsonLiteHttp.ReadBodyAsync", StringComparison.Ordinal);
        Assert.True(guard >= 0 && read >= 0 && guard < read,
            "the content-type guard must precede the read: catching the failure afterwards is the defect, "
            + "because the reader would parse a non-JSON body and report it as malformed JSON instead of as the wrong content type");
    }

    [Fact(DisplayName = "EVERY body-bearing action gets the guard, not just the first — the binder is generated, so the fix is one change covering the whole surface and this is what proves it is not per-endpoint")]
    public void Every_body_bearing_action_gets_the_guard()
    {
        var code = EmittedCode(
            """[Post("things")]""", "Create([CurrentUser] System.Guid userId, BodyProbe.Payload dto)",
            """[Put("things/{id}")]""", "Replace([CurrentUser] System.Guid userId, System.Guid id, BodyProbe.Payload dto)");

        var guards = code.Split(Guard).Length - 1;
        var reads = code.Split("JsonLiteHttp.ReadBodyAsync").Length - 1;

        Assert.Equal(2, reads);
        Assert.Equal(reads, guards);
    }

    [Fact(DisplayName = "the catch is NOT widened to InvalidOperationException — a catch that broad would relabel real server faults as caller errors, which is worse than the defect it replaces")]
    public void The_catch_is_not_widened_to_invalid_operation_exception()
    {
        var code = EmittedCode("""[Post("things")]""", "Create([CurrentUser] System.Guid userId, BodyProbe.Payload dto)");

        Assert.Contains("catch (global::System.Text.Json.JsonException)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (global::System.InvalidOperationException)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("catch (global::System.Exception)", code, StringComparison.Ordinal);
        Assert.DoesNotContain("catch {", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the three body refusals stay distinguishable — wrong media type, unparseable body and absent body each name their own condition, so a caller can tell which mistake they made")]
    public void The_three_body_refusals_remain_distinguishable()
    {
        var code = EmittedCode("""[Post("things")]""", "Create([CurrentUser] System.Guid userId, BodyProbe.Payload dto)");

        Assert.Contains("""{\"error\":\"request body must be JSON\"}""", code, StringComparison.Ordinal);
        Assert.Contains("""{\"error\":\"invalid JSON body\"}""", code, StringComparison.Ordinal);
        Assert.Contains("""{\"error\":\"request body required\"}""", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal message is a CONSTANT and never echoes the caller's Content-Type, which would splice attacker-chosen bytes into a hand-built JSON string literal")]
    public void The_refusal_message_does_not_echo_the_callers_content_type()
    {
        var code = EmittedCode("""[Post("things")]""", "Create([CurrentUser] System.Guid userId, BodyProbe.Payload dto)");

        var refusal = code.Substring(code.IndexOf(Guard, StringComparison.Ordinal));
        refusal = refusal.Substring(0, refusal.IndexOf("return;", StringComparison.Ordinal));

        Assert.Contains("request body must be JSON", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("ContentType\"", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("ctx.Request.ContentType", refusal, StringComparison.Ordinal);
        Assert.DoesNotContain("Headers", refusal, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an action with NO body parameter gets no content-type guard at all — the refusal is scoped to body binding and does not start rejecting GETs")]
    public void An_action_without_a_body_gets_no_guard()
    {
        var code = EmittedCode("""[Get("things")]""", "Read([CurrentUser] System.Guid userId, string? q)");

        Assert.DoesNotContain(Guard, code, StringComparison.Ordinal);
        Assert.DoesNotContain("request body must be JSON", code, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonLiteHttp.ReadBodyAsync", code, StringComparison.Ordinal);
    }

    private const string Guard =
        "if (!global::Microsoft.AspNetCore.Http.HttpRequestJsonExtensions.HasJsonContentType(ctx.Request))";

    private const string Payload = """
        namespace BodyProbe
        {
            public sealed class Payload
            {
                [Neemle.ApiLite.Validation.Required] public string? Name { get; set; }
            }

            public partial class ProbeJson : System.Text.Json.Serialization.JsonSerializerContext
            {
            }
        }
        """;

    private static string Probe(params string[] attributesAndSignatures)
    {
        var actions = new System.Text.StringBuilder();
        for (var i = 0; i < attributesAndSignatures.Length; i += 2)
            actions.Append($"""
                    {attributesAndSignatures[i]}
                    public System.Threading.Tasks.Task<IResult> {attributesAndSignatures[i + 1]} =>
                        System.Threading.Tasks.Task.FromResult(Results.Ok());

            """);

        return $$"""
            using Microsoft.AspNetCore.Http;
            using Neemle.ApiLite;

            namespace BodyProbe;

            [ApiController(Versioned = true)]
            public class ProbeController
            {
            {{actions}}
            }
            """ + "\n" + Payload;
    }

    private static string EmittedCode(params string[] attributesAndSignatures)
    {
        GeneratorCompileHarness.NewDriver(new ApiGenerator())
            .RunGeneratorsAndUpdateCompilation(Compile(Probe(attributesAndSignatures)), out var output, out var diagnostics);

        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));

        var text = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith("ApiLite.Endpoints.g.cs", StringComparison.Ordinal))
            .Select(t => t.ToString()));
        Assert.False(string.IsNullOrWhiteSpace(text), "the generator produced no ApiLite.Endpoints.g.cs");

        return string.Join('\n', text.Split('\n')
            .Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "BodyGuardProbe",
        [CSharpSyntaxTree.ParseText(source)],
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static readonly MetadataReference[] References = EndpointRuntimeHarness.References();
}
