using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-129: the compiled list-mode tool. One source built in both modes, so what must not change is compared.
[Trait("Layer", "Integration")]
public sealed class ValidationMcpListBodyTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace ToolList
        {
            public sealed record Done(string Seen);

            public static class DoneView
            {
                public static string Render(Done done) => done.Seen;
            }

            public static class Rules
            {
                public static bool Explodes(string? value) => value is null || value.StartsWith('x')
                    ? true
                    : throw new InvalidOperationException("handed a refused value");

                public static string? Says(string? value) => value == "bad" ? "<b>\"no\"</b> \ud800" : null;
            }

            public sealed record Line([property: Required] string? Sku = null);

            public sealed record Body(
                [property: Required] string? Name = null,
                [property: Pattern("^x+$"), Check(typeof(Rules), nameof(Rules.Explodes))] string? Code = null,
                [property: Valid] List<Line>? Lines = null,
                [property: Check(typeof(Rules), nameof(Rules.Says))] string? Note = null);

            [ApiController("tools")]
            public sealed class ToolController
            {
                private static Task<Outcome<Done>> Saw() => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));

                [McpTool("t.body", Description = "body", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Keep(Body body) => Saw();

                [McpTool("t.renamed", Description = "renamed", Mask = "Refused", View = typeof(DoneView),
                    Arguments = ["body.Name = title | headline", "body.Lines = rows"])]
                public Task<Outcome<Done>> Renamed(Body body) => Saw();

                [Authorize]
                [Post("gated")]
                [McpTool("t.gated", Description = "gated", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Gated([ApiParam("m", Values = new[] { "a" })] string mode, Body body) =>
                    Saw();

                [Authorize]
                [RequirePermission("list.write")]
                [Post("permitted")]
                [McpTool("t.permitted", Description = "permitted", Mask = "Refused", View = typeof(DoneView))]
                public Task<Outcome<Done>> Permitted(Body body) => Saw();
            }

            [McpToolHost]
            public partial class ToolMcp : McpHost
            {
                // No RegistrationGenerator runs here, so the host names its own tools.
                protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

                protected override Task<string>? Dispatch(
                    string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, services, caller, id, userId, arguments);
            }
        }
        """;

    private static readonly Lazy<Assembly> Listed = new(() => Load("list"));

    private static readonly Lazy<Assembly> First = new(() => Load("first"));

    private static readonly Guid Caller = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static Assembly Load(string errors)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ToolList", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = errors,
            }),
            new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    // The whole answer of one call, as the wrapper wrote it.
    private static async Task<string> Call(Assembly assembly, string tool, string arguments, Guid? user = null)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var host = Activator.CreateInstance(assembly.GetType("ToolList.ToolMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var userId = user ?? Caller;
        return await (Task<string>)dispatch.Invoke(
            host, [tool, services, new McpCaller(userId.ToString()), "1", userId, parsed.RootElement])!;
    }

    private static (bool Refused, string Text, JsonElement Structured) Read(string answer)
    {
        using var document = JsonDocument.Parse(answer);
        var result = document.RootElement.GetProperty("result");
        return (result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            result.GetProperty("content")[0].GetProperty("text").GetString()!,
            result.TryGetProperty("structuredContent", out var structured) ? structured.Clone() : default);
    }

    private static bool Lists(JsonElement structured) =>
        structured.ValueKind == JsonValueKind.Object && structured.TryGetProperty("errors", out _);

    private static string[] Errors(JsonElement structured) =>
    [
        .. structured.GetProperty("errors").EnumerateArray()
            .Select(e => e.GetProperty("field").GetString() + "|" + e.GetProperty("code").GetString()),
    ];

    [Fact(DisplayName = "[UC-027] a valid call runs the action in both modes")]
    public async Task A_valid_call_runs()
    {
        const string arguments = """{"name":"n","lines":[{"sku":"s"}]}""";

        var listed = await Call(Listed.Value, "t.body", arguments);

        Assert.False(Read(listed).Refused);
        Assert.Equal(await Call(First.Value, "t.body", arguments), listed);
    }

    [Fact(DisplayName = "[SEC][UC-027] several violations: the first message is the text, the envelope lists them all "
                        + "with nested paths")]
    public async Task Several_violations_are_listed()
    {
        const string arguments = """{"code":"y","lines":[{"sku":"s"},{}]}""";

        var listed = Read(await Call(Listed.Value, "t.body", arguments));
        var first = Read(await Call(First.Value, "t.body", arguments));

        Assert.Equal((true, "Name is required"), (listed.Refused, listed.Text));
        Assert.Equal(first.Text, listed.Text);
        Assert.Equal(new[] { "name|required", "code|pattern", "lines[1].sku|required" }, Errors(listed.Structured));
        Assert.Equal("validation", listed.Structured.GetProperty("kind").GetString());
        Assert.False(Lists(first.Structured));
    }

    [Fact(DisplayName = "[SEC][UC-027] the envelope holds a hundred errors and says that more were dropped")]
    public async Task The_envelope_is_capped()
    {
        var lines = string.Join(",", Enumerable.Repeat("{}", 150));

        var listed = Read(await Call(Listed.Value, "t.body", "{\"name\":\"n\",\"lines\":[" + lines + "]}"));

        Assert.Equal(100, listed.Structured.GetProperty("errors").GetArrayLength());
        Assert.True(listed.Structured.GetProperty("truncated").GetBoolean());
    }

    [Fact(DisplayName = "[SEC][UC-027] markup, a quote and a lone surrogate from a check give a tool error")]
    public async Task A_hostile_check_text_is_a_tool_error()
    {
        var listed = Read(await Call(Listed.Value, "t.body", """{"name":"n","note":"bad"}"""));

        Assert.Equal((true, "<b>\"no\"</b> \ufffd"), (listed.Refused, listed.Text));
        Assert.Equal(new[] { "note|check" }, Errors(listed.Structured));
    }

    [Theory(DisplayName = "[SEC][UC-027] absent or null arguments list errors exactly when first-error mode answers "
                          + "with a validator text")]
    [InlineData("{}")]
    [InlineData("""{"name":null}""")]
    [InlineData("""{"name":""}""")]
    public async Task Empty_arguments_are_listed(string arguments)
    {
        var listed = Read(await Call(Listed.Value, "t.body", arguments));
        var first = Read(await Call(First.Value, "t.body", arguments));

        Assert.Equal((first.Refused, first.Text), (listed.Refused, listed.Text));
        Assert.Equal("Name is required", first.Text);
        Assert.True(Lists(listed.Structured));
    }

    [Theory(DisplayName = "[SEC][UC-027] field is the argument the client sent where a tool renames a member")]
    [InlineData("{}", "title|required")]
    [InlineData("""{"headline":""}""", "headline|required")]
    [InlineData("""{"title":null,"headline":null}""", "title|required")]
    [InlineData("""{"title":"n","rows":[{}]}""", "rows[0].sku|required")]
    public async Task A_renamed_member_is_named_as_sent(string arguments, string error)
    {
        var listed = Read(await Call(Listed.Value, "t.renamed", arguments));
        var first = Read(await Call(First.Value, "t.renamed", arguments));

        Assert.Equal((first.Refused, first.Text), (listed.Refused, listed.Text));
        Assert.Equal(new[] { error }, Errors(listed.Structured));
    }

    [Theory(DisplayName = "[SEC][UC-027] arguments that are no object list errors exactly when first-error mode "
                          + "answers with a validator text")]
    [InlineData("[]")]
    [InlineData("1")]
    [InlineData("\"x\"")]
    [InlineData("null")]
    public async Task Arguments_that_are_no_object(string arguments)
    {
        var listed = Read(await Call(Listed.Value, "t.body", arguments));
        var first = Read(await Call(First.Value, "t.body", arguments));

        Assert.Equal((first.Refused, first.Text), (listed.Refused, listed.Text));
        Assert.Equal(first.Text == "Name is required", Lists(listed.Structured));
    }

    [Theory(DisplayName = "[SEC][UC-027] a call refused before the validator is the same in both modes and lists "
                          + "nothing")]
    [InlineData("""{"mode":"z"}""", false)]
    [InlineData("""{"mode":"a"}""", true)]
    [InlineData("{}", false)]
    public async Task Earlier_refusals_are_unchanged(string arguments, bool anonymous)
    {
        Guid? user = anonymous ? Guid.Empty : null;

        var listed = await Call(Listed.Value, "t.gated", arguments, user);

        Assert.Equal(await Call(First.Value, "t.gated", arguments, user), listed);
        Assert.True(Read(listed).Refused);
        Assert.False(Lists(Read(listed).Structured));
        Assert.DoesNotContain("Name is required", listed, Ordinal);
    }

    // The whole answer of one tools/call as the host gives it, the checks made before the wrapper included.
    private static async Task<string> Answer(
        Assembly assembly, string tool, string arguments, IAdmissionStage admission, IAuthorizer authorizer)
    {
        var services = EndpointRuntimeHarness.BaseServices(null).AddSingleton(admission).AddSingleton(authorizer);
        await using var provider = services.BuildServiceProvider();
        var host = (McpHost)Activator.CreateInstance(assembly.GetType("ToolList.ToolMcp")!)!;
        using var request = JsonDocument.Parse(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":" + arguments + "}}");
        return await host.AnswerAsync(
            "tools/call", request.RootElement, "1", new McpCaller(Caller.ToString()), provider, new ApiLiteOptions());
    }

    // No row sends a name, so a call that reached the validator would answer "Name is required".
    [Theory(DisplayName = "[SEC][UC-027] a permission, admission, duplicate, unknown argument, wrong kind and binding "
                          + "refusal is the same in both modes and lists nothing")]
    [InlineData("permission", "t.permitted", "{}", "")]
    [InlineData("admission", "t.gated", """{"mode":"a"}""", "")]
    [InlineData("duplicate", "t.gated", """{"mode":"a","mode":"a"}""", "more than once")]
    [InlineData("unknown", "t.gated", """{"mode":"a","nope":1}""", "nope")]
    [InlineData("wrong kind", "t.gated", """{"mode":1}""", "mode")]
    [InlineData("binding", "t.gated", """{"mode":"a","lines":[{"sku":5}]}""", "")]
    public async Task Refusals_of_the_host_are_unchanged(string refusal, string tool, string arguments, string names)
    {
        var admission = new SecCountingAdmission(refusal != "admission");
        var authorizer = new EndpointRuntimeHarness.RecordingAuthorizer(refusal != "permission");

        var listed = await Answer(Listed.Value, tool, arguments, admission, authorizer);
        var first = await Answer(
            First.Value, tool, arguments, new SecCountingAdmission(refusal != "admission"),
            new EndpointRuntimeHarness.RecordingAuthorizer(refusal != "permission"));

        Assert.Equal(first, listed);
        Assert.Contains(names, listed, Ordinal);
        Assert.DoesNotContain("\"errors\"", listed, Ordinal);
        Assert.DoesNotContain("Name is required", listed, Ordinal);
        Assert.DoesNotContain("\"text\":\"ran\"", listed, Ordinal);
        Assert.Equal(refusal == "permission", authorizer.Calls.Count > 0);
        Assert.True(refusal != "admission" || admission.Asked > 0);
    }
}
