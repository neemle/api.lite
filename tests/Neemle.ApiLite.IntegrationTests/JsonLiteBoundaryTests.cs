using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// JSON at the API boundary goes through the codecs the generator emits with the embedded json.lite emitter. The same
// fixture is compiled twice, once on that path and once with ApiLiteJson=stj (a System.Text.Json context), and both
// assemblies answer the same requests: what the caller sees must not depend on which path built the endpoint.
[Trait("Layer", "Unit")]
public sealed class JsonLiteBoundaryTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            public enum Shade { Light, Dark }

            public sealed record Part(string Label, double Weight);

            public sealed record Thing(
                string Name, int Count, Guid? Owner, List<string> Tags, Shade Shade, DateTimeOffset At, double Ratio,
                string? Note, Part[] Parts, Dictionary<string, int> Scores, DateOnly Due, TimeOnly? Opens);

            [McpEnvelope]
            public sealed record Card(string Name, int Count, Guid? Owner, List<string> Tags, double Ratio, string? Note);

            public static class CardView
            {
                public static string Render(Card card) => card.Name;
            }

            public static class Samples
            {
                public static readonly Card One = new(
                    "bolt <&> é \"q\"", 3, new Guid("0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11"), new() { "a", "b" }, 0.1, null);
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            [System.Text.Json.Serialization.JsonSerializable(typeof(Card))]
            public sealed class WireJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                private static readonly System.Text.Json.JsonSerializerOptions Options = new()
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                };

                public static WireJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => Options.GetTypeInfo(type);

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)Options.GetTypeInfo(typeof(Thing));

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Card> Card =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Card>)Options.GetTypeInfo(typeof(Card));
            }

            [ApiController("things")]
            public sealed class ThingsController
            {
                [Post("")]
                public Task<Outcome<Thing>> Echo(Thing body) => Task.FromResult(Outcome<Thing>.Ok(body));

                [McpTool("things.sample", Description = "a fixed thing", Mask = "Thing unavailable",
                    View = typeof(CardView), Serialized = typeof(WireJson))]
                [Get("sample")]
                public Task<Outcome<Card>> Sample() => Task.FromResult(Outcome<Card>.Ok(Samples.One));
            }

            [McpToolHost]
            public partial class WireMcp : McpHost;
        }
        """;

    private const string Canonical =
        """{"name":"bolt <&> é \"q\"","count":3,"owner":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","tags":["a","b"],"shade":1,"at":"2026-11-28T10:00:00+02:00","ratio":0.1,"note":null,"parts":[{"label":"x","weight":1.5}],"scores":{"b":2,"a":1},"due":"2026-12-01","opens":"09:30:00"}""";

    private static readonly Lazy<Assembly> JsonLitePath = new(() => Build("jsonlite"));
    private static readonly Lazy<Assembly> ContextPath = new(() => Build("stj"));

    private static BuildProperties Mode(string mode) => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = mode,
    });

    private static GeneratorCompileHarness.Outcome Generate(string source, string mode, string name = "Wire") =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.PlatformReferences()),
            Mode(mode), new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator());

    private static Assembly Build(string mode)
    {
        var run = Generate(Fixture, mode);
        EndpointRuntimeHarness.AssertNoErrors(mode, run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static async Task<EndpointRuntimeHarness.Captured> Post(Assembly assembly, string contentType, byte[] body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/things", sp, 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = contentType;
            ctx.Request.Body = new MemoryStream(body);
        });
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] Instead(string member, string other) =>
        Utf8(Canonical.Replace(member, other, StringComparison.Ordinal));

    private static byte[] Added(string members) => Utf8("{" + members + "," + Canonical[1..]);

    public static TheoryData<string, string, byte[]> Requests => new()
    {
        { "every supported shape, escaping included", "application/json", Utf8(Canonical) },
        { "the same body behind a UTF-8 byte order mark", "application/json; charset=utf-8", [0xEF, 0xBB, 0xBF, .. Utf8(Canonical)] },
        { "an unknown member and a repeated key", "application/json", Added("\"extra\":{\"deep\":[1,2]},\"name\":\"second\"") },
        { "only one member present", "application/json", Utf8("""{"name":"only"}""") },
        { "a member spelt with another case", "application/json", Utf8(Canonical[..^1] + ",\"Name\":\"upper\"}") },
        { "an enum value the type does not name", "application/json", Instead("\"shade\":1", "\"shade\":7") },
        { "an enum spelt as a string", "application/json", Instead("\"shade\":1", "\"shade\":\"Dark\"") },
        { "a number spelt as a string", "application/json", Instead("\"count\":3", "\"count\":\"3\"") },
        { "null for a value type", "application/json", Instead("\"count\":3", "\"count\":null") },
        { "a number out of range", "application/json", Instead("\"count\":3", "\"count\":3000000000") },
        { "a fraction for an integer", "application/json", Instead("\"count\":3", "\"count\":1.5") },
        { "a malformed GUID", "application/json", Instead("\"owner\":\"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11\"", "\"owner\":\"not-a-guid\"") },
        { "a date spelt in ISO 8601 and a time of day without seconds", "application/json", Instead("\"due\":\"2026-12-01\",\"opens\":\"09:30:00\"", "\"due\":\"2027-01-31\",\"opens\":\"7:05\"") },
        { "a date that does not exist", "application/json", Instead("\"due\":\"2026-12-01\"", "\"due\":\"2026-02-30\"") },
        { "a date and time where a date belongs", "application/json", Instead("\"due\":\"2026-12-01\"", "\"due\":\"2026-12-01T00:00:00\"") },
        { "a date as an object of its parts", "application/json", Instead("\"due\":\"2026-12-01\"", "\"due\":{\"year\":2026,\"month\":12,\"day\":1}") },
        { "a time of day past midnight", "application/json", Instead("\"opens\":\"09:30:00\"", "\"opens\":\"24:00:00\"") },
        { "a trailing comma", "application/json", Utf8(Canonical[..^1] + ",}") },
        { "a comment", "application/json", Utf8(Canonical[..^1] + " /* c */}") },
        { "truncated JSON", "application/json", Utf8("""{"name":""") },
        { "two values", "application/json", Utf8("""{"name":"a"} {}""") },
        { "an empty body", "application/json", [] },
        { "a JSON null body", "application/json", Utf8("null") },
        { "an array where an object belongs", "application/json", Utf8("[]") },
        { "a body that is not declared JSON", "text/plain", Utf8(Canonical) },
    };

    [Theory(DisplayName = "a REST body is accepted or refused, and the OK value written, exactly as the System.Text.Json context path does it: status, content type and bytes")]
    [MemberData(nameof(Requests))]
    public async Task The_rest_boundary_matches_the_context_path(string label, string contentType, byte[] body)
    {
        var expected = await Post(ContextPath.Value, contentType, body);
        var actual = await Post(JsonLitePath.Value, contentType, body);

        Assert.True(expected.StatusCode == actual.StatusCode && expected.ContentType == actual.ContentType
                    && expected.Text == actual.Text,
            $"{label}: context path answered {expected.StatusCode} {expected.ContentType} {expected.Text}; "
            + $"json.lite path answered {actual.StatusCode} {actual.ContentType} {actual.Text}");
    }

    [Fact(DisplayName = "the OK value of the json.lite path is the JSON of the value, with the Results.Json content type, so the side-by-side comparison above is not two empty answers agreeing")]
    public async Task The_json_lite_answer_is_the_value()
    {
        var answer = await Post(JsonLitePath.Value, "application/json", Utf8(Canonical));

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("application/json; charset=utf-8", answer.ContentType);
        Assert.Equal(
            """{"name":"bolt \u003C\u0026\u003E \u00E9 \u0022q\u0022","count":3,"owner":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","tags":["a","b"],"shade":1,"at":"2026-11-28T10:00:00+02:00","ratio":0.1,"note":null,"parts":[{"label":"x","weight":1.5}],"scores":{"b":2,"a":1},"due":"2026-12-01","opens":"09:30:00"}""",
            answer.Text);
        var refused = await Post(JsonLitePath.Value, "application/json", Utf8("""{"name":"""));
        Assert.Equal(400, refused.StatusCode);
        Assert.Equal("""{"error":"invalid JSON body"}""", refused.Text);
    }

    private static async Task<string> CallSample(Assembly assembly)
    {
        var host = Activator.CreateInstance(assembly.GetType("Wire.WireMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        using var arguments = JsonDocument.Parse("{}");
        var call = (Task<string>)dispatch.Invoke(host, ["things.sample", sp, null, "7", Guid.Empty, arguments.RootElement])!;
        return await call;
    }

    [Fact(DisplayName = "an [McpEnvelope] OK value is the same structuredContent on both paths, and is really there")]
    public async Task The_mcp_envelope_matches_the_context_path()
    {
        var expected = await CallSample(ContextPath.Value);
        var actual = await CallSample(JsonLitePath.Value);

        Assert.Equal(expected, actual);
        using var document = JsonDocument.Parse(actual);
        var structured = document.RootElement.GetProperty("result").GetProperty("structuredContent");
        Assert.Equal("bolt <&> é \"q\"", structured.GetProperty("name").GetString());
        Assert.Equal("b", structured.GetProperty("tags")[1].GetString());
    }

    [Fact(DisplayName = "the json.lite path reads the body and writes the OK value and the envelope through the generated codecs and nothing of System.Text.Json's context")]
    public void The_json_lite_path_emits_codec_calls_only()
    {
        var run = Generate(Fixture, "jsonlite");
        var endpoints = run.Text("ApiLite.Endpoints.g.cs");
        var tools = run.Text("ApiLite.McpTools.g.cs");

        Assert.Contains("global::Neemle.ApiLite.JsonLiteHttp.ReadBodyAsync<global::Wire.Thing>(ctx.Request)", endpoints, StringComparison.Ordinal);
        Assert.True(endpoints.Contains("new global::Neemle.ApiLite.JsonLiteResult<global::Wire.Thing>(__v!, __o.OkStatusCode)", StringComparison.Ordinal), endpoints);
        Assert.Contains("global::Neemle.JsonLite.JsonCodec<global::Wire.Card>.Serialize(__v)", tools, StringComparison.Ordinal);
        foreach (var context in new[] { "ReadFromJsonAsync", "Results.Json", "WireJson", "JsonSerializer.Serialize" })
        {
            Assert.DoesNotContain(context, endpoints, StringComparison.Ordinal);
            Assert.DoesNotContain(context, tools, StringComparison.Ordinal);
        }
        Assert.Contains("JsonCodec<global::Wire.Thing>.Register(", run.Text(JsonCodecGenerator.HintName), StringComparison.Ordinal);
        Assert.Contains("JsonCodec<global::Wire.Card>.Register(", run.Text(JsonCodecGenerator.HintName), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "with ApiLiteJson=stj the context path is emitted as before and no codec file is written")]
    public void The_context_path_emits_no_codecs()
    {
        var run = Generate(Fixture, "stj");

        Assert.Contains("ReadFromJsonAsync(global::Wire.WireJson.Default.Thing)", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
        Assert.Contains("global::System.Text.Json.JsonSerializer.Serialize(__v, global::Wire.WireJson.Default.Card)", run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(run.Output.SyntaxTrees, t => t.FilePath.EndsWith(JsonCodecGenerator.HintName, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "on the json.lite path an [McpTool] needs no Serialized context; on the context path its absence is still refused")]
    public void Serialized_is_needed_only_on_the_context_path()
    {
        var bare = Fixture.Replace(", Serialized = typeof(WireJson)", "", StringComparison.Ordinal);
        Assert.NotEqual(Fixture, bare);

        Assert.DoesNotContain(Generate(bare, "jsonlite").Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains(Generate(bare, "stj").Diagnostics,
            d => d.Id == "APILITE007" && d.GetMessage().Contains("no Serialized context", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "an ApiLiteJson value that names neither path is refused with APILITE029")]
    public void An_unknown_json_mode_is_refused()
    {
        var refusal = Assert.Single(Generate(Fixture, "newtonsoft").Diagnostics, d => d.Id == "APILITE029");
        Assert.Contains("'newtonsoft'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain(Generate(Fixture, "jsonlite").Diagnostics, d => d.Id == "APILITE029");
    }

    private const string RootsFixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        [assembly: Neemle.JsonLite.JsonLiteRoot(typeof(Roots.Named))]

        namespace Roots
        {
            public sealed record Body(string A);
            public sealed record Row(int B);
            public sealed record Query(string Q);
            [McpEnvelope] public sealed record Envelope(string C);
            public sealed record Named(string D);
            public sealed record Marked(string E);
            public sealed class MarkAttribute : Attribute { }
            [Mark] public sealed record CarriesMark(string F);
            public sealed record Unreached(string G);

            [ApiController("roots")]
            public sealed class RootsController
            {
                [Post("")]
                public Task<Outcome<List<Row>>> Create(Body body) => Task.FromResult(Outcome<List<Row>>.Ok(new()));

                [Get("{id}")]
                public Task<Outcome<Unreached>> Read(Guid id, string? q) => Task.FromResult(Outcome<Unreached>.NotFound("none"));
            }
        }
        """;

    [Fact(DisplayName = "the codec roots are every request body, every Outcome<T> value, every [McpEnvelope] type, [assembly: JsonLiteRoot] and the JsonLiteRootAttributes markers, and nothing else")]
    public void The_roots_are_the_boundary_types()
    {
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.JsonLiteRootAttributes"] = "Roots.MarkAttribute",
        });
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Roots", RootsFixture, GeneratorCompileHarness.PlatformReferences()),
            properties, new JsonCodecGenerator());
        var codecs = run.Text(JsonCodecGenerator.HintName);

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        foreach (var registered in new[]
                 {
                     "global::Roots.Body", "global::System.Collections.Generic.List<global::Roots.Row>", "global::Roots.Row",
                     "global::Roots.Envelope", "global::Roots.Named", "global::Roots.CarriesMark", "global::Roots.Unreached",
                 })
            Assert.Contains("JsonCodec<" + registered + ">.Register(", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Roots.Marked>", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("global::Roots.Query>", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonCodec<global::System.Guid>.Register(", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonCodec<string>.Register(", codecs, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an assembly with no boundary type writes no codec file")]
    public void No_boundary_type_no_codec_file()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Empty", "namespace Empty { public sealed record Nothing(int A); }", GeneratorCompileHarness.PlatformReferences()),
            new JsonCodecGenerator());

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.Output.SyntaxTrees, t => t.FilePath.EndsWith(JsonCodecGenerator.HintName, StringComparison.Ordinal));
    }

    private const string AdaptersFixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Adapted
        {
            public sealed record Patch(
                Clearable<Guid> Parent, Clearable<int> Points, StrictNumeric<double> Rank,
                IReadOnlyDictionary<string, object?>? Fields, FieldObjectValue? Place, ConfiguredFieldMap? Map);

            [ApiController("patches")]
            public sealed class PatchesController
            {
                [Post("")]
                public Task<Outcome<Patch>> Echo(Patch body) => Task.FromResult(Outcome<Patch>.Ok(body));
            }
        }
        """;

    private static readonly Lazy<Assembly> AdaptedPath = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Adapted", AdaptersFixture, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("adapters", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Patch(string body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(AdaptedPath.Value, "/api/v1/patches", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Utf8(body));
        });
    }

    [Theory(DisplayName = "the value types this package owns cross a REST body through their adapters: three clear states, a string-spelt Clearable, scalar maps with sorted keys, objects of scalars")]
    [InlineData(
        """{}""",
        """{"parent":null,"points":null,"rank":null,"fields":null,"place":null,"map":null}""")]
    [InlineData(
        """{"parent":"","points":"","rank":""}""",
        """{"parent":"","points":"","rank":"","fields":null,"place":null,"map":null}""")]
    [InlineData(
        """{"parent":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","points":"5","rank":2.5}""",
        """{"parent":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","points":5,"rank":2.5,"fields":null,"place":null,"map":null}""")]
    [InlineData(
        """{"fields":{"b":1,"a":"x","c":null,"d":true},"place":{"name":"n","lat":1.5},"map":{"z":1,"a":"x","t":["p","q"]}}""",
        """{"parent":null,"points":null,"rank":null,"fields":{"b":1,"a":"x","c":null,"d":true},"place":{"lat":1.5,"name":"n"},"map":{"a":"x","t":["p","q"],"z":1}}""")]
    public async Task The_adapters_round_trip(string body, string echoed)
    {
        var answer = await Patch(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(echoed, answer.Text);
    }

    [Theory(DisplayName = "a value an adapter does not admit is a malformed body, answered like any other: 400 invalid JSON body")]
    [InlineData("""{"rank":"2.5"}""")]
    [InlineData("""{"rank":true}""")]
    [InlineData("""{"parent":"not-a-guid"}""")]
    [InlineData("""{"points":"five"}""")]
    [InlineData("""{"place":{"name":["x"]}}""")]
    [InlineData("""{"place":{"a":1,"a":2}}""")]
    [InlineData("""{"place":[1]}""")]
    [InlineData("""{"map":{"a":{"b":[1]}}}""")]
    [InlineData("""{"map":{"a":1,"a":2}}""")]
    [InlineData("""{"map":[1]}""")]
    public async Task The_adapters_refuse_what_they_do_not_admit(string body)
    {
        var answer = await Patch(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("""{"error":"invalid JSON body"}""", answer.Text);
    }

    [Fact(DisplayName = "an object-typed value is read as System.Text.Json reads it, a JsonElement (null stays null), and written by what it holds")]
    public void An_object_value_is_a_json_element()
    {
        var reader = new Utf8JsonReader("""{"a":[1,"x"]}"""u8);
        reader.Read();
        var read = JsonLiteAdapters.ReadObject(ref reader, JsonLiteReadOptions.Default);
        var element = Assert.IsType<JsonElement>(read);
        Assert.Equal("""{"a":[1,"x"]}""", element.GetRawText());
        Assert.Equal(JsonTokenType.EndObject, reader.TokenType);

        var nothing = new Utf8JsonReader("null"u8);
        nothing.Read();
        Assert.Null(JsonLiteAdapters.ReadObject(ref nothing, JsonLiteReadOptions.Default));

        Assert.Equal("""[null,"s",true,1.5,2,3,["p"],{"a":[1,"x"]}]""", Written(writer =>
        {
            writer.WriteStartArray();
            foreach (var value in new object?[] { null, "s", true, 1.5, 2, 3L, new List<string> { "p" }, element })
                JsonLiteAdapters.WriteObject(writer, value);
            writer.WriteEndArray();
        }));
        var refusal = Assert.Throws<InvalidOperationException>(() => Written(writer => JsonLiteAdapters.WriteObject(writer, new Uri("http://x"))));
        Assert.Contains("System.Uri", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "StrictNumeric<T> refuses a number spelt as a string even when the caller's read options would take one")]
    public void Strict_numeric_ignores_numbers_from_strings()
    {
        var lenient = new JsonLiteReadOptions { NumbersFromStrings = true };
        var reader = new Utf8JsonReader("\"5\""u8);
        reader.Read();
        try
        {
            JsonLiteAdapters.ReadStrictNumeric<int>(ref reader, lenient, JsonLiteRead.Int32);
            Assert.Fail("a string-spelt number was admitted");
        }
        catch (JsonException)
        {
        }

        var number = new Utf8JsonReader("5"u8);
        number.Read();
        Assert.Equal(5, JsonLiteAdapters.ReadStrictNumeric<int>(ref number, lenient, JsonLiteRead.Int32).Value);
    }

    private static string Written(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) write(writer);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact(DisplayName = "JsonLiteResult<T> writes the registered codec's bytes with the Results.Json content type and leaves the status alone")]
    public async Task The_result_writes_the_codec_bytes()
    {
        JsonCodec<ResultProbe>.Register(
            static (writer, value) => { writer.WriteStartObject(); writer.WriteString("v", value.V); writer.WriteEndObject(); },
            static (ref Utf8JsonReader reader, JsonLiteReadOptions _) => throw new NotSupportedException());
        var sp = new ServiceCollection().BuildServiceProvider();

        var captured = await EndpointRuntimeHarness.CaptureAsync(new JsonLiteResult<ResultProbe>(new ResultProbe("<x>")), sp);

        Assert.Equal(200, captured.StatusCode);
        Assert.Equal("application/json; charset=utf-8", captured.ContentType);
        Assert.Equal("""{"v":"\u003Cx\u003E"}""", captured.Text);
    }

    private sealed record ResultProbe(string V);

    [Fact(DisplayName = "the package sets JsonLiteEmbedded wherever its generator runs, so the standalone json.lite generator stands down and an assembly's codecs are registered once")]
    public void The_standalone_generator_stands_down()
    {
        var targets = System.Xml.Linq.XDocument.Load(LibraryTree.Path("src", "Neemle.ApiLite", "assets", "Neemle.ApiLite.targets"));
        var embedded = Assert.Single(targets.Descendants("JsonLiteEmbedded"));

        Assert.Equal("true", embedded.Value);
        Assert.Contains("'$(ApiLiteRuntimeOnly)' != 'true'", (string)embedded.Attribute("Condition")!, StringComparison.Ordinal);
        Assert.Contains("'$(JsonLiteEmbedded)' == ''", (string)embedded.Attribute("Condition")!, StringComparison.Ordinal);
    }
}
