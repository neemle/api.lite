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
public sealed class ValidationOneOfBodyTests
{
    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public enum Phase { open, closed, archived }

        public sealed record Paint(
            [property: OneOf("red", "green", "blue")] Optional<string> Color = default,
            [property: OneOf(typeof(Phase), ErrorMessage = "{Field} takes {Values}")] string? Phase = null,
            [property: OneOf("{Name}", "{{", "}")] string? Mark = null,
            [property: OneOf("a\"b", "c\\d", "e", ErrorMessage = "{Name}: {Values}")] string? Quoted = null);

        public sealed record Seen(string Result);

        [ApiController("paints")]
        public sealed class PaintsController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Paint body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("painted")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("OneOfRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/paints/one", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Theory(DisplayName = "[UC-025] an absent, a null and a listed value reach the action")]
    [InlineData("{}")]
    [InlineData("""{"color":null,"phase":null}""")]
    [InlineData("""{"color":"red"}""")]
    [InlineData("""{"color":"blue","phase":"closed"}""")]
    [InlineData("""{"color":"green","phase":"archived","mark":"{{","quoted":"a\"b"}""")]
    [InlineData("""{"mark":"{Name}","quoted":"c\\d"}""")]
    public async Task A_listed_value_reaches_the_action(string body)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"result":"painted"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] a value outside the set is a 400 with the default or the custom text")]
    [InlineData("""{"color":"black"}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":""}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":"red green"}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"phase":"deleted"}""", "phase takes open, closed, archived")]
    [InlineData("""{"phase":"0"}""", "phase takes open, closed, archived")]
    [InlineData("""{"mark":"{Values}"}""", "Mark must be one of: {Name}, {{, }")]
    [InlineData("""{"quoted":"x"}""", "Quoted: a\"b, c\\d, e")]
    [InlineData("""{"color":"black","phase":"deleted"}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":" BLUE "}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":"Green"}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"phase":"Closed"}""", "phase takes open, closed, archived")]
    [InlineData("""{"phase":" archived "}""", "phase takes open, closed, archived")]
    [InlineData("""{"mark":"{name}"}""", "Mark must be one of: {Name}, {{, }")]
    [InlineData("""{"quoted":"A\"B"}""", "Quoted: a\"b, c\\d, e")]
    public async Task A_value_outside_the_set_is_refused(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private const string McpSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxSet
        {
            public enum Phase { open, closed, archived }

            public sealed record Paint(
                [property: OneOf("red", "green", "blue")] string Color,
                [property: OneOf(typeof(Phase), ErrorMessage = "{Field} takes {Values}")] string? Phase);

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
                [McpTool("paint.set", Description = "set a paint", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Paint body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "painted" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public FixtureHost() { }

                public Task<string>? Run(string name, IServiceProvider scope, McpCaller pat, string id, Guid userId,
                    System.Text.Json.JsonElement arguments) => GeneratedTool(name, scope, pat, id, userId, arguments);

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
            "OneOfMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.True(
            run.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generators refused the fixture: "
            + string.Join(" | ", run.Diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("FxSet.FixtureHost")!;
    });

    private static JsonElement Call(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        var pat = new McpCaller(Caller.ToString());
        var host = Activator.CreateInstance(Host.Value)!;
        var run = Host.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, ["paint.set", null, pat, "1", Caller, arguments.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route the tool to a wrapper");
        using var doc = JsonDocument.Parse(((Task<string>)invoked!).GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("result").Clone();
    }

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    [Theory(DisplayName = "[UC-025] an MCP body with listed values runs the action")]
    [InlineData("""{"color":"red"}""")]
    [InlineData("""{"color":"green","phase":null}""")]
    [InlineData("""{"color":"blue","phase":"archived"}""")]
    public void Mcp_listed_values_run_the_action(string arguments)
    {
        var result = Call(arguments);

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("painted", Text(result));
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP body outside the set is a tool error with the default or the custom "
                          + "text")]
    [InlineData("""{"color":"black"}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":""}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":"red","phase":"deleted"}""", "phase takes open, closed, archived")]
    [InlineData("""{"color":" GREEN "}""", "Color must be one of: red, green, blue")]
    [InlineData("""{"color":"blue","phase":"Archived"}""", "phase takes open, closed, archived")]
    public void Mcp_a_value_outside_the_set_is_refused(string arguments, string message)
    {
        var result = Call(arguments);

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains(message, Text(result), Ordinal);
        Assert.DoesNotContain("painted", Text(result), Ordinal);
    }
}
