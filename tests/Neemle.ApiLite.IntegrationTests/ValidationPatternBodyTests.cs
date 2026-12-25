using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationPatternBodyTests
{
    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Order(
            [property: Pattern("^[A-Z]{3}-\\d{4}$")] string? Code = null,
            [property: Pattern("\\A[a-z]+\\z", ErrorMessage = "{Field} must match {Pattern}")] string? Sku = null,
            [property: Pattern("^[a-z]+$")] Optional<string> Note = default,
            [property: MaxLength(5000)] string? Remark = null);

        public sealed record Seen(string Result);

        [ApiController("orders")]
        public sealed class OrdersController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Order body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("ordered")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("PatternRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/orders/one", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Theory(DisplayName = "[UC-025] an absent, a null and a matching value reach the action")]
    [InlineData("{}")]
    [InlineData("""{"code":null,"sku":null,"note":null}""")]
    [InlineData("""{"code":"ABC-1234","sku":"bolt","note":"ok"}""")]
    public async Task A_matching_value_reaches_the_action(string body)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"result":"ordered"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] a value that does not match is a 400 with the default or the custom text")]
    [InlineData("""{"code":"abc-12"}""", "Code is not in the expected format")]
    [InlineData("""{"code":" "}""", "Code is not in the expected format")]
    [InlineData("""{"sku":"bolt\n"}""", "sku must match \\A[a-z]+\\z")]
    [InlineData("""{"note":"NO"}""", "Note is not in the expected format")]
    [InlineData("""{"code":"x","sku":"9"}""", "Code is not in the expected format")]
    [InlineData("""{"code":"","sku":"","note":""}""", "Code is not in the expected format")]
    public async Task A_value_that_does_not_match_is_refused(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    private static string Long(string member, int length) => $"\"{member}\":\"{new string('a', length)}\"";

    [Theory(DisplayName = "[UC-025] a pattern value of 1000 characters and a longer value under [MaxLength] alone "
        + "reach the action")]
    [InlineData("note", 1000)]
    [InlineData("sku", 1000)]
    [InlineData("remark", 2000)]
    public async Task A_long_value_within_its_rules_reaches_the_action(string member, int length)
    {
        var answer = await Post("{" + Long(member, length) + "}");

        Assert.Equal(200, answer.StatusCode);
    }

    [Theory(DisplayName = "[SEC][UC-025] a matching value of 1001 characters is a 400 with the text of a non-match")]
    [InlineData("note", "Note is not in the expected format")]
    [InlineData("sku", "sku must match \\A[a-z]+\\z")]
    public async Task A_value_over_the_limit_is_refused(string member, string message)
    {
        var answer = await Post("{" + Long(member, 1001) + "}");

        Assert.Equal(400, answer.StatusCode);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string McpSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxPattern
        {
            public sealed record Order(
                [property: Pattern("^[A-Z]{3}$")] string Code,
                [property: Pattern("^[a-z]+$", ErrorMessage = "{Field} must match {Pattern}")] string? Sku,
                [property: MaxLength(5000)] string? Remark = null);

            public sealed class Thing
            {
                public string Seen { get; set; } = "";
            }

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Seen;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTool("order.set", Description = "set an order", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Order body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "ordered" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }

                public Task Audit(
                    McpCaller caller, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(string name, IServiceProvider scope, McpCaller caller, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) =>
                    GeneratedTool(name, scope, caller, id, userId, arguments);

                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    private static readonly Lazy<Type> Host = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PatternMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.True(
            run.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generators refused the fixture: "
            + string.Join(" | ", run.Diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("FxPattern.FixtureHost")!;
    });

    private static JsonElement Call(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        var host = Activator.CreateInstance(Host.Value)!;
        var run = Host.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(
            host, ["order.set", null, new McpCaller(Caller.ToString()), "1", Caller, arguments.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route the tool to a wrapper");
        using var doc = JsonDocument.Parse(((Task<string>)invoked!).GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("result").Clone();
    }

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    [Theory(DisplayName = "[UC-025] an MCP body with matching values runs the action")]
    [InlineData("""{"code":"ABC"}""")]
    [InlineData("""{"code":"ABC","sku":"bolt"}""")]
    public void Mcp_matching_values_run_the_action(string arguments)
    {
        var result = Call(arguments);

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("ordered", Text(result));
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP body that does not match is a tool error with the default or the "
        + "custom text")]
    [InlineData("""{"code":"abc"}""", "Code is not in the expected format")]
    [InlineData("""{"code":"ABC","sku":"9"}""", "sku must match ^[a-z]+$")]
    [InlineData("""{"code":"","sku":null}""", "Code is not in the expected format")]
    public void Mcp_a_value_that_does_not_match_is_refused(string arguments, string message)
    {
        var result = Call(arguments);

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains(message, Text(result), Ordinal);
        Assert.DoesNotContain("ordered", Text(result), Ordinal);
    }

    [Theory(DisplayName = "[UC-025] an MCP pattern value of 1000 characters and a longer one under [MaxLength] alone "
        + "run the action")]
    [InlineData("sku", 1000)]
    [InlineData("remark", 2000)]
    public void Mcp_a_long_value_within_its_rules_runs_the_action(string member, int length)
    {
        var result = Call("{\"code\":\"ABC\"," + Long(member, length) + "}");

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("ordered", Text(result));
    }

    [Fact(DisplayName = "[SEC][UC-025] an MCP matching value of 1001 characters is the tool error of a non-match")]
    public void Mcp_a_value_over_the_limit_is_refused()
    {
        var result = Call("{\"code\":\"ABC\"," + Long("sku", 1001) + "}");

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains("sku must match ^[a-z]+$", Text(result), Ordinal);
    }
}
