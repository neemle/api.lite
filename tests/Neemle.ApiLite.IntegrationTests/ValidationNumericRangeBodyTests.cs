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

// APIL-95 (APIL-72 L08, AC5 and AC8): [Minimum] and [Maximum] through the generated REST endpoint and its JSON codec, and
// through an MCP tool, with the default text and a custom one. REST carries the Optional<int> and Optional<int?> rows
// and a Clearable<int> row: a member left out (absent, Unchanged) or null / cleared skips the rule, a present value is
// checked. MCP has no Optional<T> binder (APIL-113 refuses an Optional member at build), so its presence row is the
// Clearable<int> one: Unchanged and Cleared skip, a Set value is checked.
[Trait("Layer", "Integration")]
public sealed class ValidationNumericRangeBodyTests
{
    private const string RestPayload = """
        public sealed record Gauge(
            [property: Minimum(5)] Optional<int> Floor = default,
            [property: Maximum(9)] Optional<int?> Ceiling = default,
            [property: Minimum(1), Maximum(9, ErrorMessage = "{Field} is above {Max}")] Clearable<int> Level = default,
            [property: Minimum(0.5), Maximum(1.5)] double? Ratio = null,
            [property: Minimum(10, ErrorMessage = "{Name} needs {Min}")] int Plain = 10);

        public sealed record Seen(string Level);

        [ApiController("gauges")]
        public sealed class GaugesController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Gauge body) => Task.FromResult(Outcome<Seen>.Ok(new Seen(
                body.Level.IsSet ? "set" : body.Level.IsCleared ? "cleared" : "unchanged")));
        }
        """;

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        """ + RestPayload;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("NumericRangeRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/gauges/one", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    public static TheoryData<string, string> Accepted() => new()
    {
        { "{}", """{"level":"unchanged"}""" },
        { """{"floor":5}""", """{"level":"unchanged"}""" },
        { """{"floor":6,"ceiling":9,"ratio":0.5,"plain":10}""", """{"level":"unchanged"}""" },
        { """{"ceiling":null}""", """{"level":"unchanged"}""" },
        { """{"ratio":null}""", """{"level":"unchanged"}""" },
        { """{"ratio":1.5}""", """{"level":"unchanged"}""" },
        { """{"level":1}""", """{"level":"set"}""" },
        { """{"level":9}""", """{"level":"set"}""" },
        { """{"level":""}""", """{"level":"cleared"}""" },
        { """{"level":null}""", """{"level":"unchanged"}""" },
        { """{"plain":2147483647}""", """{"level":"unchanged"}""" },
    };

    [Theory(DisplayName = "a member left out, a JSON null, a cleared value and a value on a bound reach the action")]
    [MemberData(nameof(Accepted))]
    public async Task Absent_null_and_valid_values_reach_the_action(string body, string seen)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(seen, answer.Text);
    }

    public static TheoryData<string, string> Refused() => new()
    {
        { """{"floor":4}""", "Floor must be at least 5" },
        { """{"floor":-2147483648}""", "Floor must be at least 5" },
        { """{"ceiling":10}""", "Ceiling must be at most 9" },
        { """{"ceiling":2147483647}""", "Ceiling must be at most 9" },
        { """{"level":0}""", "Level must be at least 1" },
        { """{"level":10}""", "level is above 9" },
        { """{"ratio":0.4}""", "Ratio must be at least 0.5" },
        { """{"ratio":1.6}""", "Ratio must be at most 1.5" },
        { """{"plain":9}""", "Plain needs 10" },
        { """{"floor":4,"ceiling":10}""", "Floor must be at least 5" },
    };

    [Theory(DisplayName = "[UC-025] a value past a bound is refused with the text of its rule, the default one or the custom one, as the error body")]
    [MemberData(nameof(Refused))]
    public async Task A_value_past_a_bound_is_refused(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        Assert.Equal($$"""{"error":"{{message}}"}""", answer.Text);
    }

    // ------------------------------------------------------------------------------------------------------------
    // MCP: a body shape of a tool, bound member by member, is checked by the same validator.
    // ------------------------------------------------------------------------------------------------------------

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private const string McpSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace FxRange
        {
            public sealed record Gauge(
                [property: Minimum(1), Maximum(9, ErrorMessage = "{Field} is above {Max}")] Clearable<int> Level,
                [property: Minimum(0.5), Maximum(1.5)] double? Ratio,
                [property: Minimum(10, ErrorMessage = "{Name} needs {Min}")] int Plain,
                [property: Maximum(long.MaxValue)] long Big);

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
                [McpTool("gauge.set", Description = "set a gauge", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Set(Gauge body) => Task.FromResult(Outcome<Thing>.Ok(new Thing
                {
                    Seen = "level=" + (body.Level.IsSet ? "set" : body.Level.IsCleared ? "cleared" : "unchanged"),
                }));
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
            "NumericRangeMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        Assert.True(
            run.Diagnostics.All(d => d.Severity != DiagnosticSeverity.Error),
            "the generators refused the fixture: " + string.Join(" | ", run.Diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("FxRange.FixtureHost")!;
    });

    private static JsonElement Call(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Host.Value)!;
        var run = Host.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, ["gauge.set", null, pat, "1", Caller, arguments.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route the tool to a wrapper");
        using var doc = JsonDocument.Parse(((Task<string>)invoked!).GetAwaiter().GetResult());
        return doc.RootElement.GetProperty("result").Clone();
    }

    private static string Text(JsonElement result) => result.GetProperty("content")[0].GetProperty("text").GetString()!;

    private static string Ok(string arguments)
    {
        var result = Call(arguments);
        Assert.False(result.TryGetProperty("isError", out _), $"expected an OK answer, got: {result}");
        return Text(result);
    }

    private static string Error(string arguments)
    {
        var result = Call(arguments);
        Assert.True(result.TryGetProperty("isError", out var flag) && flag.GetBoolean(), $"expected a refusal, got: {result}");
        return Text(result);
    }

    public static TheoryData<string, string> McpAccepted() => new()
    {
        { """{"plain":10,"big":1}""", "level=unchanged" },
        { """{"level":null,"plain":10,"big":1}""", "level=unchanged" },
        { """{"level":"","plain":10,"big":1}""", "level=cleared" },
        { """{"level":1,"plain":10,"big":1}""", "level=set" },
        { """{"level":9,"plain":10,"big":1}""", "level=set" },
        { """{"level":5,"ratio":1.5,"plain":10,"big":1}""", "level=set" },
        { """{"ratio":0.5,"plain":10,"big":1}""", "level=unchanged" },
        { """{"plain":10,"big":2147483647}""", "level=unchanged" },
        { """{"plain":10,"big":9223372036854775807}""", "level=unchanged" },
    };

    [Theory(DisplayName = "an MCP body with Unchanged, Cleared or a set value in range runs the action")]
    [MemberData(nameof(McpAccepted))]
    public void Mcp_absent_cleared_and_valid_values_run_the_action(string arguments, string seen)
    {
        Assert.Equal(seen, Ok(arguments));
    }

    public static TheoryData<string, string> McpRefused() => new()
    {
        { """{"level":0,"plain":10,"big":1}""", "Level must be at least 1" },
        { """{"level":10,"plain":10,"big":1}""", "level is above 9" },
        { """{"ratio":0.4,"plain":10,"big":1}""", "Ratio must be at least 0.5" },
        { """{"ratio":1.6,"plain":10,"big":1}""", "Ratio must be at most 1.5" },
        { """{"plain":9,"big":1}""", "Plain needs 10" },
    };

    [Theory(DisplayName = "an MCP body past a bound is refused with the tool error and the REST text, the default one or the custom one")]
    [MemberData(nameof(McpRefused))]
    public void Mcp_a_value_past_a_bound_is_refused(string arguments, string message)
    {
        var refused = Error(arguments);

        Assert.Contains(message, refused, Ordinal);
        Assert.DoesNotContain("level=", refused, Ordinal);
    }
}
