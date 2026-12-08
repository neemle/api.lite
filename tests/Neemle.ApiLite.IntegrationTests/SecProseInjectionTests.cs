using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, injection (prose): text a developer puts in an attribute (a tool description, a mask, a parameter
// description) is copied by the generators into C# source and into JSON the host serves. Hostile text must stay data:
// the generated code compiles, the served JSON parses, and every string comes back exactly as it was written.
[Trait("Layer", "Integration")]
public sealed class SecProseInjectionTests
{
    private const string Template = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace SecProse;

        public sealed record Row(string Id);

        public static class RowView
        {
            public static string Render(Row row) => row.Id;
        }

        [ApiController("notes")]
        public sealed class NotesController
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("note.get", Description = __TEXT__, Mask = __MASK__, View = typeof(RowView))]
            [Get("{id}")]
            public Task<Outcome<Row>> Get([ApiParam(__PARAM__)] string id) =>
                Task.FromResult(Outcome<Row>.NotFound("gone"));
        }

        [McpToolHost]
        public partial class NotesMcp : McpHost
        {
            protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

            protected override IReadOnlyDictionary<string, string> OutputSchemas => GeneratedOutputSchemas();

            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                System.Text.Json.JsonElement arguments) =>
                GeneratedTool(name, services, caller, id, userId, arguments);
        }
        """;

    public static TheoryData<string> Hostile => new()
    {
        "say \"hi\" \\ back",
        "line1\nline2\r\n\ttabbed",
        "*/ ; System.Environment.Exit(1); /*",
        "\"\"\"; throw new System.Exception(\"x\"); //",
        "{0} {{braces}} $\"{x}\" @\"v\"",
        "ends" + (char)0x2028 + (char)0x2029 + "here",
        "é日本" + char.ConvertFromUtf32(0x1F600),
        "\\" + "u0041 and \\" + "x41 stay text",
        "<script>alert(1)</script></description>\"}],\"admin\":true,{\"x\":\"",
        "nul" + (char)0 + "byte",
    };

    [Theory(DisplayName = "[SEC][UC-007] hostile prose in a parameter description is served in the OpenAPI document as "
                          + "that exact string: the document is valid JSON and gains no member")]
    [MemberData(nameof(Hostile))]
    public void An_api_param_description_is_served_as_data(string text)
    {
        var assembly = Compile(text);

        var document = SecOpenApi.Document(assembly);

        using var doc = JsonDocument.Parse(document);
        var operation = doc.RootElement.GetProperty("paths").GetProperty("/api/v1/notes/{id}").GetProperty("get");
        var members = operation.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["operationId", "parameters", "responses", "tags"], members);
        var parameter = operation.GetProperty("parameters")[0];
        Assert.Equal(text, parameter.GetProperty("description").GetString());
    }

    [Theory(DisplayName = "[SEC][UC-008] hostile prose in a tool description is served by tools/list as that exact "
                          + "string, and the generated code that carries it compiled")]
    [MemberData(nameof(Hostile))]
    public async Task A_tool_description_is_listed_as_data(string text)
    {
        var host = Host(Compile(text));

        var listed = await host.AnswerAsync(
            "tools/list", Request("tools/list", null), "1", new McpCaller(null), null!, new ApiLiteOptions());

        using var doc = JsonDocument.Parse(listed);
        var tool = Assert.Single(doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray());
        Assert.Equal("note.get", tool.GetProperty("name").GetString());
        Assert.Equal(text, tool.GetProperty("description").GetString());
        var hint = tool.GetProperty("inputSchema").GetProperty("properties").GetProperty("id");
        Assert.Contains(text, hint.GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-009] hostile prose in a mask is answered by tools/call as that exact string "
                          + "(braces aside: a mask has no escape for one)")]
    [MemberData(nameof(Hostile))]
    public async Task A_mask_is_answered_as_data(string text)
    {
        var host = Host(Compile(text));

        var answer = await host.AnswerAsync(
            "tools/call", Request("tools/call", "{\"name\":\"note.get\",\"arguments\":{\"id\":\"x\"}}"), "1",
            new McpCaller(null), BaseServices(null).BuildServiceProvider(), new ApiLiteOptions());

        using var doc = JsonDocument.Parse(answer);
        var result = doc.RootElement.GetProperty("result");
        Assert.True(result.GetProperty("isError").GetBoolean());
        Assert.Equal(Unbraced(text), result.GetProperty("content")[0].GetProperty("text").GetString());
    }

    // A Mask has no escape for '{': one always opens a placeholder, so the mask carries the text without braces.
    private static string Unbraced(string text) =>
        text.Replace("{", "", StringComparison.Ordinal).Replace("}", "", StringComparison.Ordinal);

    private static Assembly Compile(string text)
    {
        var literal = SymbolDisplay.FormatLiteral(text, quote: true);
        var param = SymbolDisplay.FormatLiteral(text.Replace("{", "{{", StringComparison.Ordinal), quote: true);
        var mask = SymbolDisplay.FormatLiteral(Unbraced(text), quote: true);
        var source = Template.Replace("__TEXT__", literal, StringComparison.Ordinal)
            .Replace("__MASK__", mask, StringComparison.Ordinal)
            .Replace("__PARAM__", param, StringComparison.Ordinal);
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecProse", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());
        var errors = run.Diagnostics.Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.Id + ": " + d.GetMessage()).ToArray();
        Assert.True(errors.Length == 0, string.Join(" | ", errors));
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static McpHost Host(Assembly assembly) =>
        (McpHost)Activator.CreateInstance(assembly.GetType("SecProse.NotesMcp")!)!;

    private static JsonElement Request(string method, string? parameters)
    {
        var text = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"" + method + "\""
            + (parameters is null ? "" : ",\"params\":" + parameters) + "}";
        return JsonDocument.Parse(text).RootElement;
    }
}
