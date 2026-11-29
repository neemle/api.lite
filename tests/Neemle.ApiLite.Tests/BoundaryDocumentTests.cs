using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.JsonLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The members an application uses for JSON it exchanges outside a generated endpoint: typed text for a token or an
// outbound body, the JSON-RPC id of a body read before the MCP host, a configured-field container from a body the action
// reads itself, quoted prose tokens, the OpenAPI document with expanded configured maps, and a hand-narrowed schema on a
// JsonLiteValue envelope member.
[Trait("Layer", "Unit")]
public sealed class BoundaryDocumentTests
{
    private static readonly JsonLiteValue Sample = JsonLiteValue.Parse("""{"b":[1,2.50,"é<>"],"a":null}""");

    [Fact(DisplayName = "JsonLiteHttp writes a value as the codec does, as text and as UTF-8, and reads it back")]
    public void Typed_text_round_trips()
    {
        var text = JsonLiteHttp.ToJson(Sample);
        Assert.Equal(JsonCodec<JsonLiteValue>.Serialize(Sample), text);
        Assert.Equal("{\"b\":[1,2.50,\"\\u00E9\\u003C\\u003E\"],\"a\":null}", text);
        Assert.Equal(Encoding.UTF8.GetBytes(text), JsonLiteHttp.ToUtf8Json(Sample));
        Assert.Equal(Sample, JsonLiteHttp.FromJson<JsonLiteValue>(text));
        Assert.ThrowsAny<JsonException>(() => JsonLiteHttp.FromJson<JsonLiteValue>("{"));
    }

    [Theory(DisplayName = "JsonLiteHttp.TryFromJson refuses blank and malformed text and reads anything else")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  \n", false)]
    [InlineData("{\"a\":", false)]
    [InlineData("[1] 2", false)]
    [InlineData("{\"a\":1}", true)]
    [InlineData(" 7 ", true)]
    public void Try_from_json(string? text, bool read)
    {
        Assert.Equal(read, JsonLiteHttp.TryFromJson<JsonLiteValue>(text, out var value));
        if (read) Assert.Equal(JsonLiteValue.Parse(text!), value);
        else Assert.Null(value);
    }

    [Theory(DisplayName = "McpRpcId.Recover answers the id's raw text from a well-formed body and null otherwise")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":\"a\\u0041\",\"method\":\"x\"}", true, "\"a\\u0041\"")]
    [InlineData("""{"id":7.50}""", true, "7.50")]
    [InlineData("""{"id":1,"id":2}""", true, "2")]
    [InlineData("""{"id":{"k":1}}""", true, null)]
    [InlineData("""{"id":{"k":1}}""", false, "{\"k\":1}")]
    [InlineData("""{"id":null}""", true, null)]
    [InlineData("""[{"id":1}]""", true, null)]
    [InlineData("""{"id":1""", true, null)]
    [InlineData("", true, null)]
    public void Recover_rpc_id(string body, bool scalarOnly, string? expected) =>
        Assert.Equal(expected, McpRpcId.Recover(Encoding.UTF8.GetBytes(body), scalarOnly));

    [Theory(DisplayName = "McpProse.Quoted quotes a token as a JSON string literal with relaxed escaping")]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\"b\\c", "\"a\\\"b\\\\c\"")]
    [InlineData("<é&'>", "\"<é&'>\"")]
    [InlineData("tab\tnl\n\u0001", "\"tab\\tnl\\n\\u0001\"")]
    public void Quoted(string token, string expected)
    {
        Assert.Equal(expected, McpProse.Quoted(token));
        Assert.Equal("\"" + JsonEncodedText.Encode(token, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"", McpProse.Quoted(token));
    }

    private static Task<ConfiguredMapBody> Read(string body)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return ConfiguredMapBody.ReadAsync(ctx.Request, "fields", allowsStringArrayValues: true, allowsObjectValues: false);
    }

    [Theory(DisplayName = "ConfiguredMapBody tells an unreadable, a non-object, an absent and a refused container apart")]
    [InlineData("", ConfiguredMapBodyStatus.Unreadable)]
    [InlineData("{\"fields\":", ConfiguredMapBodyStatus.Unreadable)]
    [InlineData("[1]", ConfiguredMapBodyStatus.NotAnObject)]
    [InlineData("null", ConfiguredMapBodyStatus.NotAnObject)]
    [InlineData("{}", ConfiguredMapBodyStatus.Absent)]
    [InlineData("{\"fields\":null}", ConfiguredMapBodyStatus.Absent)]
    [InlineData("{\"fields\":{\"a\":{\"b\":1}}}", ConfiguredMapBodyStatus.Refused)]
    [InlineData("{\"fields\":3}", ConfiguredMapBodyStatus.Refused)]
    public async Task Container_statuses(string body, ConfiguredMapBodyStatus status)
    {
        var read = await Read(body);
        Assert.Equal(status, read.Status);
        Assert.Null(read.Value);
        Assert.Equal(status == ConfiguredMapBodyStatus.Refused, read.Refusal is not null);
    }

    [Fact(DisplayName = "ConfiguredMapBody admits a container as the MCP binder does and refuses with the binder's sentence")]
    public async Task Container_matches_the_binder()
    {
        var read = await Read("""{"fields":{"n":2.5,"s":"x","t":["a","b"],"z":null},"other":1}""");
        Assert.Equal(ConfiguredMapBodyStatus.Supplied, read.Status);
        Assert.Equal(["n", "s", "t", "z"], read.Value!.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("x", read.Value["s"]);
        Assert.Null(read.Value["z"]);

        const string refused = """{"fields":{"a":{"b":1}}}""";
        using var doc = JsonDocument.Parse(refused);
        Assert.False(McpArgs.TryConfiguredMap(doc.RootElement, "fields", true, false, out _, out var expected));
        Assert.Equal(expected, (await Read(refused)).Refusal);
    }

    private const string Schemas =
        "\"Plain\":{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"string\",\"description\":\"é <raw> — kept\"}}},"
        + "\"Holder\":{\"type\":\"object\",\"properties\":{\"id\":{ \"type\" : \"string\" },"
        + "\"fields\":{\"type\":\"object\",\"description\":\"unexpanded\",\"properties\":{},\"anyOf\":[],\"x-kept\":[1, 2]}},"
        + "\"required\":[\"id\"]}";

    [Fact(DisplayName = "OpenApiDocument composes the document around the fragments and merges non-empty fragments")]
    public void Compose_and_merge()
    {
        Assert.Equal("a,b", OpenApiDocument.Merge(["", "a", "", "b"]));
        Assert.Equal(
            "{\"openapi\":\"3.0.1\",\"info\":{\"title\":\"Demo \\\"API\\\"\",\"version\":\"1.2\"},\"paths\":{P},"
            + "\"components\":{\"securitySchemes\":{\"bearer\":{\"type\":\"http\",\"scheme\":\"bearer\"}},\"schemas\":{S}}}",
            OpenApiDocument.Compose(new OpenApiInfo("Demo \"API\"", "1.2", "3.0.1"), "P", "S", [new OpenApiSecurityScheme("bearer", "http", "bearer")]));
        Assert.Contains("\"securitySchemes\":{}", OpenApiDocument.Compose(new OpenApiInfo("t", "v"), "", "", []), StringComparison.Ordinal);
        Assert.StartsWith("{\"openapi\":\"3.0.3\",", OpenApiDocument.Compose(new OpenApiInfo("t", "v"), "", "", []), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "OpenApiDocument reads the configured-map points of several fragments")]
    public void Points()
    {
        Assert.Empty(OpenApiDocument.ConfiguredMapPoints(["", ""]));
        Assert.Equal(
            [new ConfiguredMapPoint("Holder", "fields"), new ConfiguredMapPoint("B", "c")],
            OpenApiDocument.ConfiguredMapPoints(["{\"schema\":\"Holder\",\"container\":\"fields\"}", "", "{\"schema\":\"B\",\"container\":\"c\"}"]));
    }

    [Fact(DisplayName = "an expansion rewrites only the container and keeps every other schema, member and property byte for byte")]
    public void Expand_keeps_the_rest()
    {
        var expansion = new ConfiguredMapExpansion("for \"one\" tenant", [
            new ConfiguredMapVariant("Task", [
                new ConfiguredMapKey("size", "\"type\":\"number\"", "how big", true),
                new ConfiguredMapKey("tag\"q", "\"type\":\"string\",\"enum\":[\"a\"]", "a tag", false),
            ]),
            new ConfiguredMapVariant("Bare", []),
        ]);
        Assert.Equal(
            "\"Plain\":{\"type\":\"object\",\"properties\":{\"x\":{\"type\":\"string\",\"description\":\"é <raw> — kept\"}}},"
            + "\"Holder\":{\"type\":\"object\",\"properties\":{\"id\":{ \"type\" : \"string\" },"
            + "\"fields\":{\"type\":\"object\",\"x-kept\":[1, 2],\"description\":\"for \\\"one\\\" tenant\",\"anyOf\":["
            + "{\"title\":\"Task\",\"type\":\"object\",\"properties\":{\"size\":{\"type\":\"number\",\"description\":\"how big\"},"
            + "\"tag\\\"q\":{\"type\":\"string\",\"enum\":[\"a\"],\"description\":\"a tag\"}},\"required\":[\"size\"]},"
            + "{\"title\":\"Bare\",\"type\":\"object\",\"properties\":{}}]}},\"required\":[\"id\"]}",
            OpenApiDocument.ExpandConfiguredMaps(Schemas, [new ConfiguredMapPoint("Holder", "fields")], expansion));
    }

    [Fact(DisplayName = "no point leaves the schemas as they are, and no variant expands to an empty properties object")]
    public void Expand_edges()
    {
        var none = new ConfiguredMapExpansion("d", []);
        Assert.Same(Schemas, OpenApiDocument.ExpandConfiguredMaps(Schemas, [], none));
        Assert.Contains(
            "\"fields\":{\"type\":\"object\",\"x-kept\":[1, 2],\"description\":\"d\",\"properties\":{}}",
            OpenApiDocument.ExpandConfiguredMaps(Schemas, [new ConfiguredMapPoint("Holder", "fields")], none), StringComparison.Ordinal);
    }

    private const string EnvelopeFixture = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Stamped
        {
            [McpEnvelope]
            public sealed record Stamp
            {
                public required string Key { get; init; }

                [McpSchemaFragment("{ \"type\": [\"object\",\"string\",\"null\"] }")]
                [McpSchemaProse("who wrote it")]
                public JsonLiteValue? Provenance { get; init; }
            }

            public static class StampView
            {
                public static string Render(Stamp stamp) => stamp.Key;
            }

            [ApiController("stamps")]
            public sealed class StampController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("stamp.read", Description = "read", Mask = "Nothing", View = typeof(StampView))]
                [Get("one")]
                public Task<Outcome<Stamp>> Read() => Task.FromResult(Outcome<Stamp>.Ok(new Stamp
                {
                    Key = "k", Provenance = JsonLiteValue.Parse("{\"by\":\"agent\",\"at\":1.50}"),
                }));
            }

            [McpToolHost]
            public partial class StampMcp : McpHost;
        }
        """;

    private static GeneratorCompileHarness.Outcome Stamped() =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Stamped", EnvelopeFixture, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLiteJson"] = "jsonlite" }),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());

    [Fact(DisplayName = "a JsonLiteValue envelope member takes a hand-written schema, published verbatim, and the value is written as it is held")]
    public async Task Fragment_on_any_json()
    {
        var run = Stamped();
        EndpointRuntimeHarness.AssertNoErrors("stamped", run.Diagnostics);
        Assert.Contains(
            """\"provenance\":{\"type\":[\"object\",\"string\",\"null\"],\"description\":\"who wrote it\"}""",
            run.Text("ApiLite.McpTools.g.cs"), StringComparison.Ordinal);

        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var host = Activator.CreateInstance(assembly.GetType("Stamped.StampMcp")!)!;
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        using var args = JsonDocument.Parse("{}");
        var call = (Task<string>)host.GetType().GetMethod("GeneratedToolCall", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(host, ["stamp.read", sp, null, "1", Guid.Empty, new McpArguments(args.RootElement)])!;
        using var answer = JsonDocument.Parse(await call);
        Assert.Equal(
            """{"key":"k","provenance":{"by":"agent","at":1.50}}""",
            answer.RootElement.GetProperty("result").GetProperty("structuredContent").GetRawText());
    }
}
