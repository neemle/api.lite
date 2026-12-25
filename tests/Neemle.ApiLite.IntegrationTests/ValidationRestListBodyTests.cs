using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-127: the compiled list-mode endpoint. The same source built in both modes, so what must not change is compared.
[Trait("Layer", "Integration")]
public sealed class ValidationRestListBodyTests
{
    private const string Source = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Listed
        {
            public sealed record Done(string Seen);

            public static class Rules
            {
                public static bool Explodes(string? value) =>
                    value!.StartsWith('x') ? true : throw new InvalidOperationException("handed a refused value");
            }

            public sealed class Line
            {
                [Required, JsonPropertyName("item_sku")] public string? Sku { get; set; }
            }

            public sealed class Body
            {
                [Required, JsonPropertyName("user_name")] public string? Name { get; set; }

                [MinLength(2, ErrorMessage = "say \"{Field}\" \\ twice")] public string? Tag { get; set; }

                [Required, Pattern("^x+$"), Check(typeof(Rules), nameof(Rules.Explodes))]
                public string? Code { get; set; }

                [Valid] public List<Line>? Lines { get; set; }
            }

            public sealed class Mapped
            {
                [McpConfiguredMap] public IReadOnlyDictionary<string, object?>? Fields { get; set; }

                [Required] public string? Must { get; set; }
            }

            [ApiController("listed")]
            public sealed class ListedController
            {
                private static Task<Outcome<Done>> Saw() => Task.FromResult(Outcome<Done>.Ok(new Done("ran")));

                [Post("body")] public Task<Outcome<Done>> Keep(Body body) => Saw();

                [Post("items/{key}")]
                public Task<Outcome<Done>> Item(
                    [ApiParam("k", MinLength = 2)] string key,
                    [ApiParam("m", Values = new[] { "a" })] string? mode, Body body) => Saw();

                [Post("map")] public Task<Outcome<Done>> Map(Mapped body) => Saw();
            }
        }
        """;

    private static readonly Lazy<Assembly> Listed = new(() => Load("list"));

    private static readonly Lazy<Assembly> First = new(() => Load("first"));

    private static Assembly Load(string errors)
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Listed", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteValidationErrors"] = errors,
            }),
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static async Task<(int Status, string Text)> Post(
        Assembly assembly, string route, string body, string query = "", string type = "application/json",
        string key = "ab")
    {
        await using var services = BaseServices(Guid.NewGuid().ToString()).BuildServiceProvider();
        var endpoint = Endpoints(assembly, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/listed/" + route);
        var values = new Dictionary<string, string> { ["key"] = key };
        var answer = await InvokeAsync(endpoint, services, values, context =>
        {
            context.Request.Method = "POST";
            context.Request.ContentType = type;
            context.Request.QueryString = new QueryString(query);
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        });
        return (answer.StatusCode, answer.Text);
    }

    [Theory(DisplayName = "[UC-027] a valid body runs the action in both modes")]
    [InlineData("""{"user_name":"n","tag":"ab","code":"x"}""")]
    [InlineData("""{"user_name":"n","tag":"ab","code":"xx","lines":[{"item_sku":"s"}]}""")]
    public async Task A_valid_body_passes(string body)
    {
        Assert.Equal(200, (await Post(Listed.Value, "body", body)).Status);
        Assert.Equal(200, (await Post(First.Value, "body", body)).Status);
    }

    [Fact(DisplayName = "[UC-027] one violation is a one-element array")]
    public async Task One_violation_is_listed()
    {
        var response = await Post(Listed.Value, "body", """{"tag":"ab","code":"x"}""");

        Assert.Equal(
            (400, """{"error":"Name is required","errors":[{"field":"user_name","code":"required","message":"Name is required"}]}"""),
            response);
    }

    [Fact(DisplayName = "[SEC][UC-027] several violations come in declaration order with the REST names, nested paths "
                        + "and escaped texts, and error is the first-error answer")]
    public async Task Several_violations_are_listed()
    {
        const string body = """{"tag":"a","code":"y","lines":[{"item_sku":"s"},{}]}""";

        var listed = await Post(Listed.Value, "body", body);
        var first = await Post(First.Value, "body", body);

        Assert.Equal(400, listed.Status);
        Assert.Equal(
            """{"error":"Name is required","errors":["""
            + """{"field":"user_name","code":"required","message":"Name is required"},"""
            + """{"field":"tag","code":"minLength","message":"say \"tag\" \\ twice"},"""
            + """{"field":"code","code":"pattern","message":"Code is not in the expected format"},"""
            + """{"field":"lines[1].item_sku","code":"required","message":"Sku is required"}]}""",
            listed.Text);
        Assert.Equal((400, """{"error":"Name is required"}"""), first);
    }

    [Fact(DisplayName = "[SEC][UC-027] a null is refused by [Required] and not handed to the check: 400, not 500")]
    public async Task A_null_is_not_handed_to_a_check()
    {
        var response = await Post(Listed.Value, "body", """{"user_name":"n","tag":"ab","code":null}""");

        Assert.Equal(400, response.Status);
        Assert.StartsWith("""{"error":"Code is required",""", response.Text, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-027] the answer holds a hundred errors and says that more were dropped")]
    public async Task The_answer_is_truncated_at_the_cap()
    {
        var lines = string.Join(",", Enumerable.Repeat("{}", 150));

        var response = await Post(
            Listed.Value, "body", "{\"user_name\":\"n\",\"tag\":\"ab\",\"code\":\"x\",\"lines\":[" + lines + "]}");

        using var document = JsonDocument.Parse(response.Text);
        Assert.Equal(400, response.Status);
        Assert.Equal(100, document.RootElement.GetProperty("errors").GetArrayLength());
        Assert.True(document.RootElement.GetProperty("truncated").GetBoolean());
    }

    [Theory(DisplayName = "[SEC][UC-027] a refusal before the validator is the same in both modes and lists nothing")]
    [InlineData("body", "{}", "", "text/plain", "ab")]
    [InlineData("body", "not json", "", "application/json", "ab")]
    [InlineData("body", "null", "", "application/json", "ab")]
    [InlineData("body", "[]", "", "application/json", "ab")]
    [InlineData("body", "1", "", "application/json", "ab")]
    [InlineData("items/{key}", "{}", "", "application/json", "a")]
    [InlineData("items/{key}", "{}", "?mode=z", "application/json", "ab")]
    [InlineData("items/{key}", "{}", "?mode=a&mode=a", "application/json", "ab")]
    [InlineData("map", """{"fields":{"a":[1]}}""", "", "application/json", "ab")]
    public async Task Earlier_refusals_are_unchanged(
        string route, string body, string query, string type, string key)
    {
        var listed = await Post(Listed.Value, route, body, query, type, key);

        Assert.Equal(await Post(First.Value, route, body, query, type, key), listed);
        Assert.Equal(400, listed.Status);
        Assert.DoesNotContain("\"errors\"", listed.Text, Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-027] a lone surrogate key with a refused value is a 400 JSON body in both modes")]
    public async Task A_lone_surrogate_map_key_is_refused()
    {
        const string body = """{"must":"m","fields":{"\ud800":["x"]}}""";

        foreach (var assembly in new[] { Listed.Value, First.Value })
        {
            var response = await Post(assembly, "map", body);

            Assert.Equal(400, response.Status);
            using var document = JsonDocument.Parse(response.Text);
            Assert.True(document.RootElement.TryGetProperty("error", out _));
        }
    }
}
