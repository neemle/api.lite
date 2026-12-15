using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationItemsBodyTests
{
    private const string RestSource = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Basket(
            [property: MinItems(2), MaxItems(3)] int[]? Numbers = null,
            [property: MinItems(1)] List<string>? Names = null,
            [property: MaxItems(2)] IReadOnlyList<int>? Marks = null,
            [property: MinItems(1, ErrorMessage = "{Field} needs {Min}")] IReadOnlyCollection<string>? Notes = null,
            [property: MinItems(2), MaxItems(3)] Optional<List<int>> Extras = default);

        public sealed record Owned([property: Required, MinItems(1)] string[]? Owners = null);

        public sealed record Seen(string Result);

        [ApiController("baskets")]
        public sealed class BasketsController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Basket body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("stored")));

            [Post("owned")]
            public Task<Outcome<Seen>> Own(Owned body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("stored")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("ItemsRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string route, string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/baskets/" + route, sp, 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    [Theory(DisplayName = "[UC-025] an absent, a null and a list of an allowed size reach the action")]
    [InlineData("one", "{}")]
    [InlineData("one", """{"numbers":null,"names":null,"marks":null,"notes":null,"extras":null}""")]
    [InlineData("one", """{"numbers":[1,2],"names":["a"],"marks":[],"notes":["n"],"extras":[1,2]}""")]
    [InlineData("one", """{"numbers":[1,2,3],"marks":[1,2],"extras":[1,2,3]}""")]
    [InlineData("owned", """{"owners":["a"]}""")]
    public async Task An_allowed_size_reaches_the_action(string route, string body)
    {
        var answer = await Post(route, body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal("""{"result":"stored"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] a list of a size outside the bounds is a 400 with the rule's text")]
    [InlineData("one", """{"numbers":[]}""", "Numbers must have at least 2 items")]
    [InlineData("one", """{"numbers":[1]}""", "Numbers must have at least 2 items")]
    [InlineData("one", """{"numbers":[1,2,3,4]}""", "Numbers must have at most 3 items")]
    [InlineData("one", """{"names":[]}""", "Names must have at least 1 items")]
    [InlineData("one", """{"marks":[1,2,3]}""", "Marks must have at most 2 items")]
    [InlineData("one", """{"notes":[]}""", "notes needs 1")]
    [InlineData("one", """{"extras":[1]}""", "Extras must have at least 2 items")]
    [InlineData("one", """{"extras":[1,2,3,4]}""", "Extras must have at most 3 items")]
    [InlineData("owned", "{}", "Owners is required")]
    [InlineData("owned", """{"owners":null}""", "Owners is required")]
    [InlineData("owned", """{"owners":[]}""", "Owners must have at least 1 items")]
    public async Task A_size_outside_the_bounds_is_refused(string route, string body, string message)
    {
        var answer = await Post(route, body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        using var error = JsonDocument.Parse(answer.Text);
        Assert.Equal(message, error.RootElement.GetProperty("error").GetString());
    }

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private const string McpSource = """
        using System;
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxItems
        {
            public sealed record Paint(
                [property: MinItems(2), MaxItems(3)] IReadOnlyList<string> Colors,
                [property: MaxItems(1)] List<string>? Tags,
                [property: MinItems(2), MaxItems(3)] IReadOnlyList<Guid>? Ids);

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
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("paint.set", Description = "set a paint", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Paint body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "painted" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    Pat pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                public Task<string>? Run(string name, IServiceProvider scope, Pat pat, string id, Guid userId,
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
            "ItemsMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.True(
            run.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generators refused the fixture: "
            + string.Join(" | ", run.Diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("FxItems.FixtureHost")!;
    });

    private static JsonElement Call(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Host.Value)!;
        var run = Host.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, ["paint.set", null, pat, "1", Caller, arguments.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route the tool to a wrapper");
        using var doc = JsonDocument.Parse(((Task<string>)invoked!).GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("result").Clone();
    }

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    [Theory(DisplayName = "[UC-025] an MCP body with lists of an allowed size runs the action")]
    [InlineData("""{"colors":["a","b"]}""")]
    [InlineData("""{"colors":["a","b","c"],"tags":["t"]}""")]
    [InlineData("""{"colors":["a","b"],"tags":null}""")]
    public void Mcp_an_allowed_size_runs_the_action(string arguments)
    {
        var result = Call(arguments);

        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        Assert.Equal("painted", Text(result));
    }

    [Theory(DisplayName = "[SEC][UC-025] an MCP body with a list outside the bounds is a tool error with the text")]
    [InlineData("""{"colors":["a"]}""", "Colors must have at least 2 items")]
    [InlineData("""{"colors":"a"}""", "Colors must have at least 2 items")]
    [InlineData("""{"colors":["a","b","c","d"]}""", "Colors must have at most 3 items")]
    [InlineData("""{"colors":["a","b"],"tags":["t","u"]}""", "Tags must have at most 1 items")]
    public void Mcp_a_size_outside_the_bounds_is_refused(string arguments, string message)
    {
        var result = Call(arguments);

        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"got: {result}");
        Assert.Contains(message, Text(result), Ordinal);
        Assert.DoesNotContain("painted", Text(result), Ordinal);
    }

    private const string One = "\"11111111-1111-1111-1111-111111111111\"";
    private const string Two = "\"22222222-2222-2222-2222-222222222222\"";
    private const string Junk = "\"junk\",7,null";

    [Theory(DisplayName = "[SEC][UC-025] a Guid set is counted after the binder dropped what it cannot read")]
    [InlineData(One + "," + Junk, "Ids must have at least 2 items")]
    [InlineData(One + "," + Two + "," + Junk, null)]
    [InlineData(One + "," + Two + "," + One + "," + Junk, null)]
    [InlineData(One + "," + Two + "," + One + "," + Two + "," + Junk, "Ids must have at most 3 items")]
    public void Mcp_a_guid_set_is_counted_without_its_junk(string ids, string? message)
    {
        var result = Call("""{"colors":["a","b"],"ids":[""" + ids + "]}");

        Assert.Equal(message is not null, result.TryGetProperty("isError", out var flag) && flag.GetBoolean());
        Assert.Contains(message ?? "painted", Text(result), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] the two attributes keep the ErrorMessage and Code they are given")]
    public void The_attributes_keep_their_named_properties()
    {
        var least = new MinItemsAttribute(1) { ErrorMessage = "few", Code = "a" };
        var most = new MaxItemsAttribute(2) { ErrorMessage = "many", Code = "b" };

        Assert.Equal(("few", "a", "many", "b"), (least.ErrorMessage, least.Code, most.ErrorMessage, most.Code));
    }
}
