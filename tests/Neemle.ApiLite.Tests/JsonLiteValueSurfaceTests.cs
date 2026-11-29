using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// A JsonLiteValue carries any JSON across both surfaces: a REST body, an MCP argument, an OK value and an [McpEnvelope]
// member. It is published with no type (the empty schema), every JSON kind is accepted, and a value is written back as it
// arrived. json.lite's own ignore and name attributes take precedence over System.Text.Json's and over WireIgnore.
[Trait("Layer", "Unit")]
public sealed class JsonLiteValueSurfaceTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.JsonLite;

        namespace Anything
        {
            [McpEnvelope]
            public sealed record Echo
            {
                [McpSchemaProse("what was sent")]
                public required JsonLiteValue Value { get; init; }

                public required IReadOnlyList<JsonLiteValue> Seen { get; init; }

                [JsonLiteIgnore(JsonLiteIgnoreCondition.Never)]
                [WireIgnore]
                public string Kept { get; init; } = "kept";

                [JsonLiteName("renamed")]
                [System.Text.Json.Serialization.JsonPropertyName("loser")]
                public string Named { get; init; } = "n";

                [JsonLiteIgnore]
                public string Dropped { get; init; } = "d";
            }

            public static class EchoView
            {
                public static string Render(Echo echo) => echo.Value.ToJsonString();
            }

            [ApiController("anything")]
            public sealed class AnythingController
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("anything.echo", Description = "echo", Mask = "Nothing to echo", View = typeof(EchoView))]
                [Post("echo")]
                public Task<Outcome<Echo>> Send(JsonLiteValue value) =>
                    Task.FromResult(Outcome<Echo>.Ok(new Echo { Value = value, Seen = new[] { value, JsonLiteValue.Null } }));

                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("anything.maybe", Description = "maybe", Mask = "Nothing", View = typeof(EchoView))]
                [Post("maybe")]
                public Task<Outcome<Echo>> Maybe(JsonLiteValue? value) =>
                    Task.FromResult(Outcome<Echo>.Ok(new Echo { Value = value ?? JsonLiteValue.String("absent"), Seen = Array.Empty<JsonLiteValue>() }));
            }

            [McpToolHost]
            public partial class AnythingMcp : McpHost;
        }
        """;

    private static GeneratorCompileHarness.Outcome Generate() =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Anything", Fixture, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property.ApiLiteJson"] = "jsonlite" }),
            new ApiGenerator(), new McpToolGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = Generate();
        EndpointRuntimeHarness.AssertNoErrors("anything", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<JsonElement> Call(string tool, string arguments)
    {
        var host = Activator.CreateInstance(Built.Value.GetType("Anything.AnythingMcp")!)!;
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        using var args = JsonDocument.Parse(arguments);
        var call = (Task<string>)host.GetType().GetMethod("GeneratedToolCall", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(host, [tool, sp, null, "1", Guid.Empty, new McpArguments(args.RootElement)])!;
        using var answer = JsonDocument.Parse(await call);
        return answer.RootElement.GetProperty("result").Clone();
    }

    [Theory(DisplayName = "an MCP argument of type JsonLiteValue takes every JSON kind and the value comes back as it was sent")]
    [InlineData("""{"a":[1,2.50,"x"],"b":null}""")]
    [InlineData("""[true,"y",{}]""")]
    [InlineData("7.0")]
    [InlineData("\"text\"")]
    [InlineData("false")]
    public async Task Any_kind_is_bound_and_written_back(string value)
    {
        var result = await Call("anything.echo", "{\"value\":" + value + "}");
        Assert.Equal(value, result.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal(
            "{\"value\":" + value + ",\"seen\":[" + value + ",null],\"kept\":\"kept\",\"renamed\":\"n\"}",
            result.GetProperty("structuredContent").GetRawText());
    }

    [Fact(DisplayName = "an optional JsonLiteValue argument reads absent and JSON null alike as absent, like every other argument")]
    public async Task Absent_and_null_are_absent()
    {
        Assert.Equal("\"absent\"", (await Call("anything.maybe", "{}")).GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("\"absent\"", (await Call("anything.maybe", """{"value":null}""")).GetProperty("content")[0].GetProperty("text").GetString());
        Assert.Equal("[]", (await Call("anything.maybe", """{"value":[]}""")).GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact(DisplayName = "tools/list publishes a JsonLiteValue argument with its description and no type, and the outputSchema describes the member as any JSON")]
    public void The_schemas_say_any_json()
    {
        var run = Generate();
        var tools = run.Text("ApiLite.McpTools.g.cs");
        Assert.Contains("\"value\", \"any\", true", GeneratorCompileHarness.Flat(tools), StringComparison.Ordinal);
        Assert.Contains(
            """\"value\":{\"description\":\"what was sent\"},\"seen\":{\"type\":\"array\",\"items\":{}},\"kept\":{\"type\":\"string\"},\"renamed\":{\"type\":\"string\"}""",
            tools, StringComparison.Ordinal);
        Assert.DoesNotContain("dropped", tools, StringComparison.Ordinal);
        Assert.DoesNotContain("loser", tools, StringComparison.Ordinal);

        var listed = McpToolsListJson.Render(
            [new McpToolSpec("t", "d", [new McpToolArgumentSpec("value", McpArgumentValidation.TypeAny, true, "any JSON"), new McpToolArgumentSpec("bare", McpArgumentValidation.TypeAny, false, null)])],
            new Dictionary<string, string>());
        Assert.Contains("\"value\":{\"description\":\"any JSON\"},\"bare\":{}", listed, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an argument declared any accepts every wire kind")]
    public void Any_accepts_every_kind()
    {
        var index = new McpToolIndex([new McpToolSpec("t", "d", [new McpToolArgumentSpec("value", McpArgumentValidation.TypeAny, true, null)])]);
        foreach (var value in new[] { "1", "\"s\"", "true", "[]", "{}" })
        {
            using var doc = JsonDocument.Parse("{\"value\":" + value + "}");
            Assert.Null(index.ValidateShape("t", new McpArguments(doc.RootElement)));
        }
        Assert.DoesNotContain(McpArgumentValidation.TypeAny, McpArgumentValidation.DeclarableTypes);
        Assert.True(McpArgumentValidation.IsRecognizedDeclaredType(McpArgumentValidation.TypeAny));
        using var absent = JsonDocument.Parse("{}");
        Assert.NotNull(index.ValidateShape("t", new McpArguments(absent.RootElement)));
    }

    [Fact(DisplayName = "a REST body of type JsonLiteValue is read whole and the OK value written back byte for byte, and OpenAPI gives it the empty schema")]
    public async Task The_rest_body_is_any_json()
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Built.Value, "/api/v1/anything/echo", sp, 2);
        var answer = await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("""{"n":1e3,"s":"é"}"""));
        });
        Assert.Equal(200, answer.StatusCode);
        Assert.StartsWith("""{"value":{"n":1e3,"s":""", answer.Text, StringComparison.Ordinal);

        var openapi = Generate().Text("ApiLite.OpenApi.g.cs");
        Assert.Contains("""\"requestBody\":{\"required\":true,\"content\":{\"application/json\":{\"schema\":{}}}}""", openapi, StringComparison.Ordinal);
    }
}
