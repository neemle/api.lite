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
public sealed class ValidationNestedCollectionBodyTests
{
    private const string RestSource = """
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public static class Seen
        {
            public static int Calls;
            public static bool Fine(string? value) { Calls++; return value != "bad"; }
        }

        public sealed record Item(
            [property: Required(ErrorMessage = "{Field} is needed")] string? Name = null,
            [property: MaxLength(3, ErrorMessage = "{Field} is too long")] string? Tag = null);

        public sealed record Counted([property: Check(typeof(Seen), "Fine")] string? Name = null);

        public sealed record Order(
            [property: Required] string? Customer = null,
            [property: Valid] IReadOnlyList<Item>? Items = null,
            [property: Valid] Optional<List<Item>> Extras = default,
            [property: Valid] Item[]? Spares = null,
            [property: Valid] List<Item?>? Maybes = null,
            [property: Valid, JsonPropertyName("the_items")] List<Item>? TheItems = null);

        public sealed record Bulk([property: Valid] List<Counted>? Rows = null);

        public sealed record Stored(string Result);

        [ApiController("orders")]
        public sealed class OrdersController
        {
            [Post("one")]
            public Task<Outcome<Stored>> Create(Order body) =>
                Task.FromResult(Outcome<Stored>.Ok(new Stored("stored")));

            [Post("bulk")]
            public Task<Outcome<Stored>> Many(Bulk body) => Task.FromResult(Outcome<Stored>.Ok(new Stored("stored")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "NestedCollectionRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string route, string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/orders/" + route, sp, 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    private const string Full =
        """{"customer":"c","items":[{"name":"a","tag":"abc"}],"extras":[{"name":"b"}],"spares":[{"name":"c"}]}""";

    [Theory(DisplayName = "[UC-025] an order with no, a null, an empty or a valid list reaches the action")]
    [InlineData("""{"customer":"c"}""")]
    [InlineData("""{"customer":"c","items":null,"extras":null,"spares":null}""")]
    [InlineData("""{"customer":"c","items":[],"extras":[],"spares":[]}""")]
    [InlineData(Full)]
    [InlineData("""{"customer":"c","maybes":[null,{"name":"a"},null]}""")]
    [InlineData("""{"customer":"c","the_items":[{"name":"a"}]}""")]
    public async Task A_valid_or_absent_list_reaches_the_action(string body)
    {
        var answer = await Post("one", body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"result":"stored"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] an invalid element is a 400 with the nested rule's text and its index")]
    [InlineData("""{"customer":"c","items":[{"name":"a"},{"name":"b"},{}]}""", "items[2].name is needed")]
    [InlineData("""{"customer":"c","items":[{"name":"a"},{"name":"b","tag":"long"}]}""", "items[1].tag is too long")]
    [InlineData("""{"customer":"c","items":[null,null,{}]}""", "items[0] must not be null")]
    [InlineData("""{"customer":"c","items":[{"name":"a"},null]}""", "items[1] must not be null")]
    [InlineData("""{"customer":"c","items":[{}, null]}""", "items[0].name is needed")]
    [InlineData("""{"customer":"c","extras":[{"name":"a"},null]}""", "extras[1] must not be null")]
    [InlineData("""{"customer":"c","spares":[{"name":"a"},null]}""", "spares[1] must not be null")]
    [InlineData("""{"customer":"c","maybes":[null,{"name":"a"},{}]}""", "maybes[2].name is needed")]
    [InlineData("""{"customer":"c","the_items":[{"name":"a"},{}]}""", "the_items[1].name is needed")]
    [InlineData("""{"customer":"c","the_items":[{"name":"a"},null]}""", "the_items[1] must not be null")]
    [InlineData("""{"customer":"c","extras":[{"name":"a"},{}]}""", "extras[1].name is needed")]
    [InlineData("""{"customer":"c","spares":[{},{}]}""", "spares[0].name is needed")]
    [InlineData("""{"items":[{}]}""", "Customer is required")]
    public async Task An_invalid_element_is_refused(string body, string message)
    {
        var answer = await Post("one", body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    private static string Rows(int count, string first)
    {
        var text = new StringBuilder("""{"rows":[""").Append(first);
        for (var i = 1; i < count; i++) text.Append(""",{"name":"ok"}""");
        return text.Append("]}").ToString();
    }

    private static int Calls() => (int)Rest.Value.GetType("Probe.Seen")!.GetField("Calls")!.GetValue(null)!;

    private static void Reset() => Rest.Value.GetType("Probe.Seen")!.GetField("Calls")!.SetValue(null, 0);

    [Fact(DisplayName = "[SEC][UC-025] a hundred thousand valid elements are accepted and each is checked once")]
    public async Task A_huge_valid_body_is_accepted()
    {
        Reset();

        var answer = await Post("bulk", Rows(100_000, """{"name":"ok"}"""));

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(100_000, Calls());
    }

    [Fact(DisplayName = "[SEC][UC-025] an invalid first element ends the check: no other element is looked at")]
    public async Task An_invalid_first_element_short_circuits()
    {
        Reset();

        var answer = await Post("bulk", Rows(100_000, """{"name":"bad"}"""));

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal(1, Calls());
    }

    [Theory(DisplayName = "[SEC][UC-025] a list of the wrong shape is a client error and leaks no type")]
    [InlineData("""{"customer":"c","items":"x"}""")]
    [InlineData("""{"customer":"c","items":{"name":"a"}}""")]
    [InlineData("""{"customer":"c","items":[1,2]}""")]
    [InlineData("""{"customer":"c","items":[[{"name":"a"}]]}""")]
    [InlineData("""{"customer":"c","items":[{"name":1}]}""")]
    public async Task A_list_of_the_wrong_shape_is_a_client_error(string body)
    {
        var answer = await Post("one", body);

        Assert.InRange(answer.StatusCode, 400, 499);
        Assert.DoesNotContain("Exception", answer.Text, Ordinal);
        Assert.DoesNotContain("Probe.", answer.Text, Ordinal);
    }

    private static readonly Guid Caller = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private const string McpSource = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxCollection
        {
            public sealed record Entry(
                [property: Required(ErrorMessage = "{Field} is needed")] string? Name = null,
                [property: MaxLength(3)] string? Tag = null,
                [property: Check(typeof(Say), "Text")] string? Note = null);

            public static class Say
            {
                public static string? Text(string? value) => value is null or "ok" ? null : "unknown sku " + value;
            }

            public sealed record Basket(
                [property: Valid] IReadOnlyList<Entry>? Entries, [property: Valid] List<Entry>? Spares = null,
                [property: Valid] List<Entry?>? Maybes = null, List<Spot>? Spots = null);

            public readonly record struct Spot(string? Name = null);

            public sealed class Thing { public string Seen { get; set; } = ""; }

            public static class ThingView { public static string Render(Thing thing) => thing.Seen; }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson { }

            public sealed class ThingController
            {
                [McpTool("basket.set", Description = "set a basket", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Basket body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "packed" }));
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
            "NestedCollectionMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        Assert.Empty(run.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Warning
            && d.Id.StartsWith("CS86", Ordinal)).Select(d => d.ToString()));
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("FxCollection.FixtureHost")!;
    });

    private static JsonElement Call(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        var host = Activator.CreateInstance(Host.Value)!;
        var run = Host.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, ["basket.set", null, new McpCaller(Caller.ToString()), "1", Caller,
            arguments.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route the tool to a wrapper");
        using var doc = JsonDocument.Parse(((Task<string>)invoked!).GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("result").Clone();
    }

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    [Theory(DisplayName = "[UC-025] an MCP body whose lists are absent, empty or valid runs the action")]
    [InlineData("""{"entries":[]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":null}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":[{"name":"b","tag":"abc"}]}""")]
    public void Mcp_a_valid_list_runs_the_action(string arguments)
    {
        var result = Call(arguments);

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("packed", Text(result));
    }

    [Theory(DisplayName = "[UC-025] an MCP list of nullable elements takes a JSON null and the action receives it")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,{"name":"b"},null]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null]}""")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[{"name":"x"},{}]}""")]
    public void Mcp_a_nullable_element_accepts_null(string arguments)
    {
        var result = Call(arguments);

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("packed", Text(result));
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP list refuses a null element of a non-nullable type with the binder's "
                          + "text, ahead of an earlier invalid element, and a non-object element of a nullable one")]
    [InlineData("""{"entries":[{"name":"a"},null]}""", "entries[1] is a null")]
    [InlineData("""{"entries":[{}],"spares":[null]}""", "spares[0] is a null")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[1]}""", "maybes[0] is a number")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[{"name":"x"},null]}""", "spots[1] is a null")]
    [InlineData("""{"entries":[{"name":"a"}],"spots":[3]}""", "spots[0] is a number")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,"x"]}""", "maybes[1] is a string")]
    public void Mcp_a_null_or_foreign_element_is_refused_by_the_binder(string arguments, string message)
    {
        var result = Call(arguments);

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains(message, Text(result), Ordinal);
        Assert.Contains("must be an object", Text(result), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP body with an invalid element is a tool error naming its runtime index")]
    [InlineData("""{"entries":[{"name":"a"}],"maybes":[null,{}]}""", "maybes[1].name is needed")]
    [InlineData("""{"entries":[{"name":"a"},{"name":"b","note":"x\u0001y"}]}""", "unknown sku x\u0001y")]
    [InlineData("""{"entries":[{"name":"a"},{"name":"b"},{}]}""", "entries[2].name is needed")]
    [InlineData("""{"entries":[{"name":"a"}],"spares":[{"name":"b"},{"name":"c","tag":"long"}]}""",
        "Tag must be at most 3 characters")]
    public void Mcp_an_invalid_element_is_refused_with_its_index(string arguments, string message)
    {
        var result = Call(arguments);

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains(message, Text(result), Ordinal);
        Assert.DoesNotContain("packed", Text(result), Ordinal);
    }
}
