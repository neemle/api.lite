using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, injection (prose) through a generated MCP host: the host puts McpMarkupLeakGate in front of the
// generated dispatcher, as docs/concepts.md says to, and a free-text argument that carries captured tool-call markup is
// refused before the action runs, while the same characters quoted in a code span or a fence reach it.
[Trait("Layer", "Integration")]
public sealed class SecMcpProseGateHostTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace SecGate;

        public sealed record Note(string Text);

        public static class Marker
        {
            public static int Calls;
        }

        public static class NoteView
        {
            public static string Render(Note note) => "stored:" + note.Text;
        }

        [ApiController("notes")]
        public sealed class NotesController
        {
            [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
            [McpTool("note.add", Description = "add", Mask = "Note unavailable", View = typeof(NoteView))]
            [Get("{content}")]
            public Task<Outcome<Note>> Add(string content)
            {
                Marker.Calls++;
                return Task.FromResult(Outcome<Note>.Ok(new Note(content)));
            }
        }

        [McpToolHost]
        public partial class GateHost : McpHost
        {
            protected override IReadOnlyList<McpToolSpec> Catalogue => GeneratedCatalogue();

            protected override IReadOnlyDictionary<string, string> OutputSchemas => GeneratedOutputSchemas();

            protected override Task<string>? Dispatch(
                string name, IServiceProvider services, McpCaller caller, string id, Guid userId,
                System.Text.Json.JsonElement arguments) =>
                McpMarkupLeakGate.Validate(name, ["content"], arguments, argument => argument == "content")
                    is { } refusal
                    ? Task.FromResult(McpWire.ToolError(id, refusal))
                    : GeneratedTool(name, services, caller, id, userId, arguments);
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("SecGate", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    // The markup is built from pieces so that no source line of this file is itself a complete tag.
    private static string Tag(string name) => "<" + name + ">";

    public static TheoryData<string> Leaks => new()
    {
        "report" + Tag("/parameter"),
        "x " + Tag("/function_calls") + " y",
        Tag("invoke") + "tail",
    };

    [Theory(DisplayName = "[SEC][UC-011] through a generated host that puts the gate in front of the dispatcher, a "
                          + "free-text argument carrying tool-call markup is refused and the action does not run")]
    [MemberData(nameof(Leaks))]
    public async Task Leaked_markup_never_reaches_the_action(string text)
    {
        var answer = await Call(text);

        Assert.True(answer.IsError);
        Assert.StartsWith("Leaked tool-call markup", answer.Text, StringComparison.Ordinal);
        Assert.Equal(0, SecProbe.Calls(Built.Value));
    }

    public static TheoryData<string> Safe => new()
    {
        "plain words",
        "quoted `" + Tag("/parameter") + "` in a span",
        "```\n" + Tag("invoke") + "\n```",
    };

    [Theory(DisplayName = "[SEC][UC-011] plain text and markup quoted in a code span or a fence reach the action, so "
                          + "the refusals above are the gate")]
    [MemberData(nameof(Safe))]
    public async Task Quoted_markup_and_plain_text_reach_the_action(string text)
    {
        var answer = await Call(text);

        Assert.False(answer.IsError);
        Assert.Equal("stored:" + text, answer.Text);
        Assert.Equal(1, SecProbe.Calls(Built.Value));
    }

    private static async Task<(bool IsError, string Text)> Call(string text)
    {
        SecProbe.Reset(Built.Value);
        var host = (McpHost)Activator.CreateInstance(Built.Value.GetType("SecGate.GateHost")!)!;
        var request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"note.add\","
            + "\"arguments\":{\"content\":" + JsonSerializer.Serialize(text) + "}}}";
        using var doc = JsonDocument.Parse(request);
        var wire = await host.AnswerAsync(
            "tools/call", doc.RootElement, "1", new McpCaller(Guid.NewGuid().ToString()),
            BaseServices(null).BuildServiceProvider(), new ApiLiteOptions());
        using var answer = JsonDocument.Parse(wire);
        var result = answer.RootElement.GetProperty("result");
        var isError = result.TryGetProperty("isError", out var flag) && flag.GetBoolean();
        return (isError, result.GetProperty("content")[0].GetProperty("text").GetString()!);
    }
}
