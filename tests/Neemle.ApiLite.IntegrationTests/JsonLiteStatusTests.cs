using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// A JSON answer with a status other than 200: Outcome<T>.Created answered 201 on both JSON paths, an action or a helper
// answering new JsonLiteResult<T>(value, status) with a codec derived from that expression, a [JsonLiteRoot] type reached
// by nothing else, and an Optional<T> member written in three states as System.Text.Json writes it.
[Trait("Layer", "Unit")]
public sealed class JsonLiteStatusTests
{
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace Statused
        {
            public sealed record Doc(string Name, int Version);

            public sealed record Held(string Holder, DateTimeOffset Until);

            public sealed record Taken(string Error, Guid Existing);

            [Neemle.JsonLite.JsonLiteRoot]
            public sealed record Receipt(string Id, int Count);

            public sealed record Unused(string A);

            [Neemle.JsonLite.JsonLiteRoot]
            public sealed record Row(
                string Id,
                [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
                Optional<string> Text);

            public static class Answers
            {
                public static JsonLiteResult<Taken> Conflict(Guid existing) => new(new Taken("taken", existing), 409);
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Doc))]
            public sealed class StatusJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                private static readonly System.Text.Json.JsonSerializerOptions Options = new()
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                };

                public static StatusJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => Options.GetTypeInfo(type);

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Doc> Doc =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Doc>)Options.GetTypeInfo(typeof(Doc));
            }

            [ApiController("docs")]
            public sealed class DocsController
            {
                [Post("")]
                public Task<Outcome<Doc>> Create(Doc body) => Task.FromResult(Outcome<Doc>.Created(body));

                [Put("current")]
                public Task<Outcome<Doc>> Replace(Doc body) => Task.FromResult(Outcome<Doc>.Ok(body));

                [Get("missing")]
                public Task<Outcome<Doc>> Missing() => Task.FromResult(Outcome<Doc>.NotFound("no such doc"));
            }

            [ApiController("locks")]
            public sealed class LocksController
            {
                [Post("held")]
                public Task<IResult> Held() =>
                    Task.FromResult<IResult>(new JsonLiteResult<Held>(new Held("ada", new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero)), 423));

                [Post("taken")]
                public Task<IResult> Taken() =>
                    Task.FromResult<IResult>(Answers.Conflict(new Guid("0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11")));
            }
        }
        """;

    private const string DocsOnly = "    [ApiController(\"locks\")]";

    private static BuildProperties Mode(string mode) => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = mode,
    });

    private static GeneratorCompileHarness.Outcome Generate(string source, string mode) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Statused_" + mode, source, GeneratorCompileHarness.PlatformReferences()),
            Mode(mode), new ApiGenerator(), new JsonCodecGenerator());

    private static Assembly Build(string source, string mode)
    {
        var run = Generate(source, mode);
        EndpointRuntimeHarness.AssertNoErrors(mode, run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    // The context path cannot answer the IResult actions (no codec is emitted there), so it is built without them.
    private static string WithoutLocks(string source)
    {
        var at = source.IndexOf(DocsOnly, StringComparison.Ordinal);
        Assert.True(at > 0);
        var end = source.LastIndexOf("    }\n", StringComparison.Ordinal) + "    }\n".Length;
        Assert.True(end > at);
        return source[..at] + source[end..];
    }

    private static readonly Lazy<Assembly> JsonLitePath = new(() => Build(Fixture, "jsonlite"));
    private static readonly Lazy<Assembly> ContextPath = new(() => Build(WithoutLocks(Fixture), "stj"));

    private static async Task<EndpointRuntimeHarness.Captured> Call(Assembly assembly, string route, int count, string method, string? body)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, route, sp, count);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = method;
            if (body is null) return;
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
    }

    [Theory(DisplayName = "Outcome<T>.Created is answered 201 with the value, Ok 200 and a refusal as before, the same on the json.lite path and the System.Text.Json context path")]
    [InlineData("/api/v1/docs", "POST", """{"name":"spec","version":3}""", 201, """{"name":"spec","version":3}""")]
    [InlineData("/api/v1/docs/current", "PUT", """{"name":"spec","version":4}""", 200, """{"name":"spec","version":4}""")]
    [InlineData("/api/v1/docs/missing", "GET", null, 404, """{"error":"no such doc"}""")]
    public async Task Created_is_201_on_both_paths(string route, string method, string? body, int status, string text)
    {
        var lite = await Call(JsonLitePath.Value, route, 5, method, body);
        var context = await Call(ContextPath.Value, route, 3, method, body);

        Assert.Equal(status, lite.StatusCode);
        Assert.Equal(text, lite.Text);
        Assert.Equal((context.StatusCode, context.ContentType, context.Text), (lite.StatusCode, lite.ContentType, lite.Text));
    }

    [Theory(DisplayName = "an IResult action answers new JsonLiteResult<T>(value, status) with that status and the codec's bytes, the codec derived from the expression, named or target-typed")]
    [InlineData("/api/v1/locks/held", 423, """{"holder":"ada","until":"2026-11-28T10:00:00+00:00"}""")]
    [InlineData("/api/v1/locks/taken", 409, """{"error":"taken","existing":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11"}""")]
    public async Task A_status_of_its_own(string route, int status, string text)
    {
        var answer = await Call(JsonLitePath.Value, route, 5, "POST", null);

        Assert.Equal(status, answer.StatusCode);
        Assert.Equal("application/json; charset=utf-8", answer.ContentType);
        Assert.Equal(text, answer.Text);
    }

    [Fact(DisplayName = "the codec roots include the T of every JsonLiteResult<T> the source writes and every [JsonLiteRoot] type, and the endpoints pass the outcome's OkStatusCode")]
    public void The_roots_and_the_status_are_emitted()
    {
        var run = Generate(Fixture, "jsonlite");
        var codecs = run.Text(JsonCodecGenerator.HintName);
        var endpoints = run.Text("ApiLite.Endpoints.g.cs");

        foreach (var type in new[] { "Held", "Taken", "Receipt", "Row", "Doc" })
            Assert.Contains("JsonCodec<global::Statused." + type + ">.Register(", codecs, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonCodec<global::Statused.Unused>.Register(", codecs, StringComparison.Ordinal);
        Assert.Contains("new global::Neemle.ApiLite.JsonLiteResult<global::Statused.Doc>(__v!, __o.OkStatusCode)", endpoints, StringComparison.Ordinal);
        Assert.Contains("Results.Json(__v, global::Statused.StatusJson.Default.Doc, null, __o.OkStatusCode)",
            Generate(WithoutLocks(Fixture), "stj").Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private const string BoundOutcome = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Bound
        {
            public readonly record struct Answer<T>(T? Value, OutcomeError? Error);

            public static class Helpers
            {
                public static Microsoft.AspNetCore.Http.IResult ToResult<T>(Answer<T> answer, System.Func<T?, Microsoft.AspNetCore.Http.IResult> ok) =>
                    ok(answer.Value);
            }

            public sealed record Doc(string Name);

            [ApiController("docs")]
            public sealed class DocsController
            {
                [Post("")]
                public Task<Answer<Doc>> Create(Doc body) => Task.FromResult(new Answer<Doc>(body, null));
            }
        }
        """;

    [Fact(DisplayName = "an outcome type bound with ApiLiteOutcome that states no OkStatusCode is answered as before, so a host's own outcome type keeps compiling")]
    public void A_bound_outcome_without_a_status_is_answered_as_before()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Bound", BoundOutcome, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteOutcome"] = "Bound.Answer<T>",
                ["build_property.ApiLiteApiHelpers"] = "Bound.Helpers",
            }),
            new ApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("bound", run.Diagnostics);
        var endpoints = run.Text("ApiLite.Endpoints.g.cs");

        Assert.Contains("new global::Neemle.ApiLite.JsonLiteResult<global::Bound.Doc>(__v!)", endpoints, StringComparison.Ordinal);
        Assert.DoesNotContain("OkStatusCode", endpoints, StringComparison.Ordinal);
    }

    private static readonly JsonSerializerOptions Stj = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        Converters = { new OptionalTextConverter() },
    };

    private sealed class OptionalTextConverter : JsonConverter<Optional<string>>
    {
        public override bool HandleNull => true;

        public override Optional<string> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Optional<string>.Of(reader.TokenType == JsonTokenType.Null ? null : reader.GetString());

        public override void Write(Utf8JsonWriter writer, Optional<string> value, JsonSerializerOptions options)
        {
            if (value.Value is null) writer.WriteNullValue();
            else writer.WriteStringValue(value.Value);
        }
    }

    private static object Row(string id, Optional<string> text) =>
        Activator.CreateInstance(JsonLitePath.Value.GetType("Statused.Row")!, id, text)!;

    private static string Lite(object row) =>
        (string)typeof(JsonCodec<>).MakeGenericType(row.GetType()).GetMethod("Serialize")!.Invoke(null, [row])!;

    private static object LiteRead(Type type, string json) =>
        typeof(JsonCodec<>).MakeGenericType(type).GetMethod("Deserialize", [typeof(string), typeof(JsonLiteReadOptions)])!
            .Invoke(null, [json, null])!;

    public static TheoryData<string, string> TriState => new()
    {
        { "absent", """{"id":"r"}""" },
        { "null", """{"id":"r","text":null}""" },
        { "value", """{"id":"r","text":"t"}""" },
    };

    [Theory(DisplayName = "an Optional<T> member with WhenWritingDefault is left out when absent, written null when present-null and as the value otherwise, byte for byte as System.Text.Json writes it, and read back to the same state")]
    [MemberData(nameof(TriState))]
    public void Optional_is_written_in_three_states(string state, string expected)
    {
        var text = state switch
        {
            "absent" => Optional<string>.Absent,
            "null" => Optional<string>.Of(null),
            _ => Optional<string>.Of("t"),
        };
        var row = Row("r", text);

        Assert.Equal(expected, Lite(row));
        Assert.Equal(expected, JsonSerializer.Serialize(row, row.GetType(), Stj));
        var back = LiteRead(row.GetType(), expected);
        Assert.Equal(text, (Optional<string>)back.GetType().GetProperty("Text")!.GetValue(back)!);
    }
}
