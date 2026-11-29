using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The MCP surface a host builds from typed values only: a Structured method returns a record and the generated wrapper
// writes it with the emitted codec; the retry receipt, the body preview, the member-omission attribute and the declared
// fragment value are library types; the request, the tool call and its arguments reach the host without a JSON node.
[Trait("Layer", "Unit")]
public sealed class McpTypedSurfaceTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Typed
        {
            public sealed record Row(string Name, int Count);

            public sealed record Rows
            {
                public int SchemaVersion => 1;

                public required string Kind { get; init; }

                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]
                public string? Note { get; init; }

                [WireIgnore]
                public string Hidden { get; init; } = "never";

                public required McpBodyPreview Body { get; init; }

                public required IReadOnlyList<Row> Items { get; init; }
            }

            public sealed record Filters(string Scope, bool Strict);

            [McpEnvelope]
            public sealed record Page
            {
                public required int Limit { get; init; }

                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]
                [McpSchemaFragment("{\"type\":[\"integer\",\"null\"]}")]
                [McpSchemaProse("next page")]
                public McpFragmentValue<int?>? NextOffset { get; init; }

                [WireIgnore(Condition = WireIgnoreCondition.WhenWritingNull)]
                [McpSchemaFragment("{\"type\":\"object\"}")]
                public McpFragmentValue<Filters>? Applied { get; init; }

                [WireIgnore]
                public string Internal { get; init; } = "";
            }

            public static class RowsView
            {
                public static string Render(Rows rows) => "rows=" + rows.Items.Count;

                public static Rows? Structured(Rows rows) => rows.Kind == "none" ? null : rows;

                public static string RenderWrite(Row row) => "wrote " + row.Name;

                public static McpIdempotentReceipt? Receipt(Row row) =>
                    McpIdempotentReceipt.For(row.Count > 0, "row", new Guid("3e2e1c55-2d1c-4c7a-9a35-6f2f9d2a7e11"), row.Count > 1);
            }

            public static class PageView
            {
                public static string Render(Page page) => "limit=" + page.Limit;
            }

            public static class Samples
            {
                public static Rows Make(string kind) => new()
                {
                    Kind = kind,
                    Body = McpBodyPreview.Carried("abcdef", 4),
                    Items = new[] { new Row("a", 1) },
                };
            }

            [ApiController("typed")]
            public sealed class TypedController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("typed.rows", Description = "rows", Mask = "Rows unavailable",
                    View = typeof(RowsView), Structured = "Structured")]
                [Get("rows")]
                public Task<Outcome<Rows>> RowsOf(string kind) => Task.FromResult(Outcome<Rows>.Ok(Samples.Make(kind)));

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("typed.write", Description = "write", Mask = "Row unavailable",
                    View = typeof(RowsView), Render = "RenderWrite", Structured = "Receipt")]
                [Post("write")]
                public Task<Outcome<Row>> Write(int count) => Task.FromResult(Outcome<Row>.Ok(new Row("w", count)));

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("typed.page", Description = "page", Mask = "Page unavailable", View = typeof(PageView))]
                [Get("page")]
                public Task<Outcome<Page>> PageOf(int limit) => Task.FromResult(Outcome<Page>.Ok(new Page
                {
                    Limit = limit,
                    NextOffset = limit == 1 ? null : McpFragmentValue.Of<int?>(limit == 2 ? null : limit * 10),
                    Applied = McpFragmentValue.Of(new Filters("all", limit > 2)),
                }));
            }

            [McpToolHost]
            public partial class TypedMcp : McpHost;
        }
        """;

    private static GeneratorCompileHarness.Outcome Generate(string source, string mode = "jsonlite") =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Typed", source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLiteJson"] = mode }),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = Generate(Fixture);
        EndpointRuntimeHarness.AssertNoErrors("typed", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<JsonElement> Call(string tool, string arguments, bool typed = false)
    {
        var host = Activator.CreateInstance(Built.Value.GetType("Typed.TypedMcp")!)!;
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        using var args = JsonDocument.Parse(arguments);
        var flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var call = typed
            ? (Task<string>)host.GetType().GetMethod("GeneratedToolCall", flags)!
                .Invoke(host, [tool, sp, null, "1", Guid.Empty, new McpArguments(args.RootElement)])!
            : (Task<string>)host.GetType().GetMethod("GeneratedTool", flags)!
                .Invoke(host, [tool, sp, null, "1", Guid.Empty, args.RootElement])!;
        using var answer = JsonDocument.Parse(await call);
        return answer.RootElement.GetProperty("result").Clone();
    }

    private static string? Structured(JsonElement result) =>
        result.TryGetProperty("structuredContent", out var s) ? s.GetRawText() : null;

    [Fact(DisplayName = "a Structured method that returns a record is written by the emitted codec: the wrapper calls McpStructured.Json and the codec registers the record")]
    public void A_typed_structured_method_is_written_by_the_codec()
    {
        var run = Generate(Fixture);
        var tools = run.Text("ApiLite.McpTools.g.cs");

        Assert.Contains("global::Neemle.ApiLite.McpStructured.Json(global::Typed.RowsView.Structured(", tools, StringComparison.Ordinal);
        Assert.Contains("global::Neemle.ApiLite.McpStructured.Json(global::Typed.RowsView.Receipt(", tools, StringComparison.Ordinal);
        var codecs = run.Text(JsonCodecGenerator.HintName);
        Assert.Contains("JsonCodec<global::Typed.Rows>.Register(", codecs, StringComparison.Ordinal);
        Assert.Contains("JsonCodec<global::Neemle.ApiLite.McpIdempotentReceipt>.Register(", codecs, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the structuredContent of a typed Structured method is the codec's JSON of the value, members omitted by WireIgnore included, and null leaves it out")]
    public async Task The_typed_value_is_the_structured_content()
    {
        var rows = await Call("typed.rows", """{"kind":"some"}""");
        Assert.Equal(
            """{"schemaVersion":1,"kind":"some","body":{"present":true,"length":6,"presentInText":true,"truncatedInText":true,"text":"abcd"},"items":[{"name":"a","count":1}]}""",
            Structured(rows));
        Assert.Equal("rows=1", rows.GetProperty("content")[0].GetProperty("text").GetString());

        var none = await Call("typed.rows", """{"kind":"none"}""");
        Assert.Null(Structured(none));
        Assert.Equal("rows=1", none.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact(DisplayName = "the retry receipt is the library's record: written only for a keyed write, replayed as the write says")]
    public async Task The_idempotent_receipt_is_a_library_record()
    {
        Assert.Null(Structured(await Call("typed.write", """{"count":0}""")));
        Assert.Equal(
            """{"schemaVersion":1,"type":"idempotent_write","entityType":"row","id":"3e2e1c55-2d1c-4c7a-9a35-6f2f9d2a7e11","replayed":false}""",
            Structured(await Call("typed.write", """{"count":1}""")));
        Assert.Equal(
            """{"schemaVersion":1,"type":"idempotent_write","entityType":"row","id":"3e2e1c55-2d1c-4c7a-9a35-6f2f9d2a7e11","replayed":true}""",
            Structured(await Call("typed.write", """{"count":2}""")));
        Assert.Null(McpIdempotentReceipt.For(false, "row", Guid.Empty, true));
    }

    [Fact(DisplayName = "an McpFragmentValue member is written as the value it holds, its key left out when the holder is null and null written when the value is")]
    public async Task A_fragment_value_is_written_as_its_value()
    {
        Assert.Equal("""{"limit":1,"applied":{"scope":"all","strict":false}}""", Structured(await Call("typed.page", """{"limit":1}""")));
        Assert.Equal("""{"limit":2,"nextOffset":null,"applied":{"scope":"all","strict":false}}""", Structured(await Call("typed.page", """{"limit":2}""")));
        Assert.Equal("""{"limit":3,"nextOffset":30,"applied":{"scope":"all","strict":true}}""", Structured(await Call("typed.page", """{"limit":3}""")));
    }

    [Fact(DisplayName = "the outputSchema of an envelope states an McpFragmentValue member by its fragment and treats WireIgnore as System.Text.Json's JsonIgnore")]
    public void The_envelope_schema_reads_fragment_values_and_wire_ignore()
    {
        var tools = run().Text("ApiLite.McpTools.g.cs");
        Assert.Contains(
            """{\"type\":\"object\",\"required\":[\"limit\"],\"properties\":{\"limit\":{\"type\":\"integer\"},\"nextOffset\":{\"type\":[\"integer\",\"null\"],\"description\":\"next page\"},\"applied\":{\"type\":\"object\"}}}""",
            tools, StringComparison.Ordinal);

        static GeneratorCompileHarness.Outcome run() => Generate(Fixture);
    }

    [Fact(DisplayName = "an McpFragmentValue member without a declared fragment is refused: there is nothing to derive")]
    public void A_fragment_value_needs_a_fragment()
    {
        var bare = Fixture.Replace("[McpSchemaFragment(\"{\\\"type\\\":\\\"object\\\"}\")]", "", StringComparison.Ordinal);
        Assert.NotEqual(Fixture, bare);
        Assert.Contains(Generate(bare).Diagnostics,
            d => d.Severity == DiagnosticSeverity.Error && d.GetMessage().Contains("whose schema is the one stated on the property", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a Structured method returning a value type is refused, and a typed one is refused on the System.Text.Json context path")]
    public void Untyped_or_context_path_structured_writers_are_refused()
    {
        var valued = Fixture.Replace("public static Rows? Structured(Rows rows) => rows.Kind == \"none\" ? null : rows;",
            "public static int Structured(Rows rows) => 1;", StringComparison.Ordinal);
        Assert.NotEqual(Fixture, valued);
        Assert.Contains(Generate(valued).Diagnostics,
            d => d.Id == "APILITE007" && d.GetMessage().Contains("a value type or void is neither", StringComparison.Ordinal));

        var context = Fixture
            .Replace("View = typeof(RowsView), Structured = \"Structured\")]", "View = typeof(RowsView), Structured = \"Structured\", Serialized = typeof(TypedJson))]", StringComparison.Ordinal)
            .Replace("    public static class RowsView", "    [System.Text.Json.Serialization.JsonSerializable(typeof(Rows))]\n    public abstract class TypedJson : System.Text.Json.Serialization.JsonSerializerContext\n    {\n        protected TypedJson() : base(null) { }\n    }\n\n    public static class RowsView", StringComparison.Ordinal);
        Assert.NotEqual(Fixture, context);
        Assert.Contains(Generate(context, "stj").Diagnostics,
            d => d.Id == "APILITE007" && d.GetMessage().Contains("with ApiLiteJson=stj there is no such codec", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "GeneratedToolCall dispatches McpArguments to the same wrapper GeneratedTool reaches with the JSON node")]
    public async Task The_typed_dispatch_reaches_the_same_wrapper()
    {
        Assert.Equal(
            (await Call("typed.rows", """{"kind":"some"}""")).GetRawText(),
            (await Call("typed.rows", """{"kind":"some"}""", typed: true)).GetRawText());
    }

    [Fact(DisplayName = "McpBodyPreview states a carried body whole or cut and an announced one without text, three readings of text kept apart")]
    public void The_body_preview_keeps_absent_null_and_text_apart()
    {
        var whole = McpBodyPreview.Carried("abc", int.MaxValue);
        Assert.True(whole is { Present: true, Length: 3, PresentInText: true, TruncatedInText: false });
        Assert.Equal(Optional<string>.Of("abc"), whole.Text);

        var cut = McpBodyPreview.Carried("abcdef", 2);
        Assert.True(cut is { Length: 6, TruncatedInText: true });
        Assert.Equal(Optional<string>.Of("ab"), cut.Text);

        var unset = McpBodyPreview.Carried(null, 2);
        Assert.True(unset is { Present: false, Length: 0, PresentInText: true, TruncatedInText: false });
        Assert.Equal(Optional<string>.Of(null), unset.Text);

        var announced = McpBodyPreview.Announced("abcdef");
        Assert.True(announced is { Present: true, Length: 6, PresentInText: false, TruncatedInText: false });
        Assert.False(announced.Text.IsPresent);
    }

    [Fact(DisplayName = "McpArguments names the members of an object, reads a string member, and carries nothing for an absent or non-object value")]
    public void Arguments_are_read_without_a_json_node()
    {
        using var doc = JsonDocument.Parse("""{"a":"x","b":5,"c":null}""");
        var args = new McpArguments(doc.RootElement);
        Assert.Equal(["a", "b", "c"], args.Names);
        Assert.Equal("x", args.String("a"));
        Assert.Null(args.String("b"));
        Assert.Null(args.String("c"));
        Assert.True(args.Has("c"));
        Assert.False(args.Has("d"));

        var absent = new McpArguments(default);
        Assert.Empty(absent.Names);
        Assert.False(absent.Has("a"));
        using var array = JsonDocument.Parse("[1]");
        Assert.Empty(new McpArguments(array.RootElement).Names);
    }

    [Theory(DisplayName = "a typed request routes tools/call to its tool call, and a call whose params name no tool is answered -32602 without reaching it")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"t","arguments":{"k":"v"}}}""", "t|k=v")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"t"}}""", "t|")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"arguments":{}}}""", "-32602")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":5}}""", "-32602")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":[]}""", "-32602")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping"}""", """{"jsonrpc":"2.0","id":1,"result":{}}""")]
    public async Task A_typed_request_routes_tool_calls(string body, string expected)
    {
        using var doc = JsonDocument.Parse(body);
        var request = new McpRequest(doc.RootElement.GetProperty("method").GetString(), "1", doc.RootElement);
        var answer = await McpJsonRpc.Route(request, () => "{}", () => "{}", call =>
            Task.FromResult(call.Name + "|" + string.Join(",", call.Arguments.Names.Select(n => n + "=" + call.Arguments.String(n)))));
        Assert.Equal(expected == "-32602" ? McpWire.RpcError("1", -32602, McpJsonRpc.ToolNameRequired) : expected, answer);
    }

    [Fact(DisplayName = "the McpArguments overloads of the tool index and the markup gate answer exactly what the JSON-node ones do")]
    public void The_argument_overloads_agree_with_the_node_ones()
    {
        var index = new McpToolIndex([new McpToolSpec("t", "d", [new McpToolArgumentSpec("note", "string", true, null)])]);
        foreach (var body in new[] { """{"note":"x"}""", """{"other":1}""", """{}""", """{"note":5}""" })
        {
            using var doc = JsonDocument.Parse(body);
            var args = new McpArguments(doc.RootElement);
            Assert.Equal(index.ValidateShape("t", doc.RootElement), index.ValidateShape("t", args));
            Assert.Equal(index.ValidateValues("t", doc.RootElement), index.ValidateValues("t", args));
        }

        using var leak = JsonDocument.Parse("""{"note":"<parameter name=\"x\">"}""");
        var refused = McpMarkupLeakGate.Validate("t", ["note"], new McpArguments(leak.RootElement), _ => true);
        Assert.NotNull(refused);
        Assert.Equal(McpMarkupLeakGate.Validate("t", ["note"], leak.RootElement, _ => true), refused);
    }

    [Fact(DisplayName = "WireIgnore is honoured by the codec on its own: a null member and a default one are left out, an Always member never written")]
    public void Wire_ignore_is_honoured_by_the_codec()
    {
        var codecs = Generate(Fixture).Text(JsonCodecGenerator.HintName);
        Assert.DoesNotContain("\"hidden\"", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("\"internal\"", codecs, StringComparison.Ordinal);
    }
}
