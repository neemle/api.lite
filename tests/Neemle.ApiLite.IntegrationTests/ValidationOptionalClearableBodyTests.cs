using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-113 (APIL-72 L19, OQ-018, AC 8 and 11): the rules of a REST body whose members are Optional<T> and Clearable<T>,
// through the generated endpoint and its JSON codec: a member left out, a JSON null, an invalid value and a valid one.
// The rules run on the inner value, only when the member holds one.
[Trait("Layer", "Integration")]
public sealed class ValidationOptionalClearableBodyTests
{
    private const string Payload = """
        public sealed record Profile(
            [property: Email(ErrorMessage = "{Field} is no address")] Optional<string> ContactMail = default,
            [property: MinLength(3)] Optional<string> Code = default,
            [property: MaxLength(3)] Optional<string> Tag = default,
            [property: Email, MinLength(3), MaxLength(9)] Clearable<int> Level = default);
        """;

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        """ + Payload + """


        public sealed record Seen(bool Mail, bool Code, bool Tag, string Level);

        [ApiController("profiles")]
        public sealed class ProfilesController
        {
            [Post("one")]
            public Task<Outcome<Seen>> Create(Profile body) => Task.FromResult(Outcome<Seen>.Ok(new Seen(
                body.ContactMail.IsPresent, body.Code.IsPresent, body.Tag.IsPresent,
                body.Level.IsSet ? "set" : body.Level.IsCleared ? "cleared" : "unchanged")));
        }
        """;

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("OptionalClearableRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/profiles/one", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    public static TheoryData<string, string> Accepted() => new()
    {
        { "{}", """{"mail":false,"code":false,"tag":false,"level":"unchanged"}""" },
        { """{"contactMail":null,"code":null,"tag":null}""", """{"mail":true,"code":true,"tag":true,"level":"unchanged"}""" },
        { """{"contactMail":"a@b","code":"abc","tag":"abc"}""", """{"mail":true,"code":true,"tag":true,"level":"unchanged"}""" },
        { """{"contactMail":"","code":"abcdef","tag":""}""", """{"mail":true,"code":true,"tag":true,"level":"unchanged"}""" },
        { """{"level":5}""", """{"mail":false,"code":false,"tag":false,"level":"set"}""" },
        { """{"level":""}""", """{"mail":false,"code":false,"tag":false,"level":"cleared"}""" },
        { """{"level":null}""", """{"mail":false,"code":false,"tag":false,"level":"unchanged"}""" },
    };

    [Theory(DisplayName = "a member left out, a JSON null and a valid value reach the action: no rule runs on an absent "
        + "or null Optional, and a Clearable<int> has no string rule to run")]
    [MemberData(nameof(Accepted))]
    public async Task Absent_null_and_valid_values_reach_the_action(string body, string seen)
    {
        var answer = await Post(body);

        Assert.Equal(200, answer.StatusCode);
        Assert.Equal(seen, answer.Text);
    }

    public static TheoryData<string, string> Refused() => new()
    {
        { """{"contactMail":"nobody"}""", "contactMail is no address" },
        { """{"contactMail":"nobody","code":"ab"}""", "contactMail is no address" },
        { """{"code":"ab"}""", "Code must be at least 3 characters" },
        { """{"code":""}""", "Code must be at least 3 characters" },
        { """{"tag":"abcd"}""", "Tag must be at most 3 characters" },
        { """{"contactMail":null,"code":"ab","tag":null}""", "Code must be at least 3 characters" },
    };

    [Theory(DisplayName = "an invalid value of an Optional<string> is refused with the text of its rule, {Field} being the wire name")]
    [MemberData(nameof(Refused))]
    public async Task An_invalid_value_is_refused(string body, string message)
    {
        var answer = await Post(body);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        Assert.Equal($$"""{"error":"{{message}}"}""", answer.Text);
    }

    [Theory(DisplayName = "[SEC][UC-025] a placeholder written as the value of a wrapper member is refused and not echoed")]
    [InlineData("{0")]
    [InlineData("{N")]
    [InlineData("}}")]
    public async Task A_placeholder_value_is_not_echoed(string hostile)
    {
        var answer = await Post($$"""{"code":"{{hostile}}"}""");

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("""{"error":"Code must be at least 3 characters"}""", answer.Text);
        Assert.DoesNotContain(hostile, answer.Text, Ordinal);
    }

    private const string McpSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe
        {
        """ + Payload + """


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
                [McpTool("thing.create", Description = "create a thing", Mask = "Thing not found or access denied",
                    View = typeof(ThingView), Serialized = typeof(ThingJson))]
                public Task<Outcome<Thing>> Create(Profile body) =>
                    Task.FromResult(Outcome<Thing>.Ok(new Thing { Seen = "created" }));
            }

            [McpToolHost]
            public partial class FixtureHost
            {
                public Task<string?> AdmitTenancy(IServiceProvider sp, string rpcId, Guid userId, McpTenancyClass scope,
                    string? tenantArg, string? scopeArg, string? kind, string? idValue) =>
                    Task.FromResult<string?>(null);

                public FixtureHost() { }

                public Task Audit(
                    McpCaller pat, Guid tenantId, Guid scopeId, string entityType, Guid entityId, string action) =>
                    Task.CompletedTask;

                private sealed record Arg(
                    string Name, string Type, bool Required, string? Hint = null, bool AcceptsBareString = false);

                private static readonly (string Name, string Desc, Arg[] Args)[] Tools =
                {
                    ("other.tool", "a tool this fixture does not generate", [new Arg("id", "string", true)]),
                };
            }
        }
        """;

    [Fact(DisplayName = "the MCP wrapper binds no Optional<T> member of a body shape, so a rule on one never reaches it: "
        + "the tool is refused at build with the member named")]
    public void The_mcp_wrapper_refuses_a_body_shape_with_an_optional_member()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "OptionalClearableMcp", McpSource, GeneratorCompileHarness.ShippedReferences());

        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());

        var refusal = Assert.Single(run.Diagnostics, d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
        var message = refusal.GetMessage();
        Assert.Contains("'ContactMail' is Neemle.ApiLite.Optional<string>", message, Ordinal);
        Assert.Contains("that type has no binder", message, Ordinal);
    }

    private static readonly BuildProperties Stj = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "stj",
    });

    private static string Validators(BuildProperties properties) => GeneratorCompileHarness.Run(
        GeneratorCompileHarness.Compile("OptionalClearableStj", RestSource, GeneratorCompileHarness.PlatformReferences()),
        properties, new ValidationGenerator()).Text("ApiLite.Validators.g.cs");

    [Fact(DisplayName = "ApiLiteJson=stj: the validator of a wrapper body is the same text on both read paths, "
        + "and the package ships no System.Text.Json converter that binds an Optional<T> or a Clearable<T> on the stj path")]
    public void The_stj_path_binds_no_wrapper_and_the_validator_does_not_depend_on_it()
    {
        var lite = Validators(JsonLite);
        var context = Validators(Stj);

        Assert.Equal(lite, context);
        Assert.Contains("if (d.ContactMail.IsPresent && d.ContactMail.Value is { })", lite, Ordinal);

        var converters = typeof(Optional<>).Assembly.GetTypes()
            .Where(t => typeof(JsonConverter).IsAssignableFrom(t))
            .Where(t => t.BaseType is { IsGenericType: true } b
                && b.GetGenericArguments().Any(a => a.IsGenericType
                    && a.GetGenericTypeDefinition() is var d && (d == typeof(Optional<>) || d == typeof(Clearable<>))))
            .ToArray();
        Assert.Empty(converters);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Optional<string>>("\"abc\""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Clearable<int>>("5"));
    }
}
