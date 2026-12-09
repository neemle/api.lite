using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Validation;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ValidationMessageBodyTests
{
    private const string Payload = """
        public sealed record Payload(
            [property: Required(ErrorMessage = "Give {Name} as {Field}", Code = "need")] string? Name,
            [property: Email(ErrorMessage = "{Field} is no address", Code = "mail")] string? Mail,
            [property: MinLength(5, ErrorMessage = "{Field} needs {Min} or more", Code = "short")] string? Code,
            [property: MaxLength(3, ErrorMessage = "{Field} holds {Max} at most", Code = "long")] string? Tag);
        """;

    private const string RestSource = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        """ + Payload + """


        [ApiController("items")]
        public sealed class ItemsController
        {
            [Post("one")]
            public Task<Outcome<Payload>> Create(Payload body) => Task.FromResult(Outcome<Payload>.Ok(body));
        }
        """;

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
                public Task<Outcome<Thing>> Create(Payload body) => Task.FromResult(Outcome<Thing>.Ok(
                    new Thing { Seen = $"created={body.Name}/{body.Mail}/{body.Code}/{body.Tag}" }));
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

    private static readonly Guid Caller = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid TokenId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static readonly Lazy<Assembly> Rest = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("MessageBodyRest", RestSource, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static readonly Lazy<Type> Mcp = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "MessageBodyMcp", McpSource, GeneratorCompileHarness.ShippedReferences());
        var run = GeneratorCompileHarness.Run(compilation, new McpToolGenerator(), new ValidationGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return GeneratorCompileHarness.EmitAndLoad(run).GetType("Probe.FixtureHost")!;
    });

    private const string Valid = """{"name":"n","mail":"a@b","code":"abcde","tag":"ab"}""";

    private static string With(string member, string value)
    {
        var body = new Dictionary<string, string>
        {
            ["name"] = "n", ["mail"] = "a@b", ["code"] = "abcde", ["tag"] = "ab",
        };
        body[member] = value;
        return JsonSerializer.Serialize(body);
    }

    public static TheoryData<string, string, string> Refusals() => new()
    {
        { "name", "", "Give Name as name" },
        { "mail", "nobody", "mail is no address" },
        { "code", "abc", "code needs 5 or more" },
        { "tag", "abcd", "tag holds 3 at most" },
    };

    public static TheoryData<string, string, string> Hostile() => new()
    {
        { "code", "{0}", "code needs 5 or more" },
        { "code", "{N}", "code needs 5 or more" },
        { "tag", "{Name}{0}", "tag holds 3 at most" },
        { "tag", "{0}{Field}", "tag holds 3 at most" },
        { "mail", "{Name}", "mail is no address" },
        { "mail", "{0}{Min}", "mail is no address" },
    };

    private static async Task<EndpointRuntimeHarness.Captured> Post(string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Rest.Value, "/api/v1/items/one", sp, 1);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }

    private static string Call(string arguments)
    {
        using var doc = JsonDocument.Parse(arguments);
        var pat = new Pat { Id = TokenId, UserId = Caller, Name = "the calling token" };
        var host = Activator.CreateInstance(Mcp.Value)!;
        var run = Mcp.Value.GetMethod("Run", BindingFlags.Public | BindingFlags.Instance)!;
        var invoked = run.Invoke(host, ["thing.create", null, pat, "1", Caller, doc.RootElement]);
        Assert.True(invoked is Task<string>, "the generated dispatcher did not route 'thing.create' to a wrapper");
        return ((Task<string>)invoked!).GetAwaiter().GetResult();
    }

    private static string McpError(string arguments)
    {
        using var doc = JsonDocument.Parse(Call(arguments));
        var result = doc.RootElement.GetProperty("result");
        Assert.True(
            result.TryGetProperty("isError", out var flag) && flag.GetBoolean(),
            $"expected a refusal, got: {doc.RootElement}");
        return result.GetProperty("content")[0].GetProperty("text").GetString()!;
    }

    [Theory(DisplayName = "REST answers 400 with the text written on the attribute, as one JSON object")]
    [MemberData(nameof(Refusals))]
    public async Task Rest_answers_with_the_custom_text(string member, string value, string expected)
    {
        var answer = await Post(With(member, value));

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("application/json", answer.ContentType);
        Assert.Equal($$"""{"error":"{{expected}}"}""", answer.Text);
    }

    [Theory(DisplayName = "the MCP body check answers with the same text as the tool error")]
    [MemberData(nameof(Refusals))]
    public void Mcp_answers_with_the_custom_text(string member, string value, string expected)
    {
        Assert.Equal(expected, McpError(With(member, value)));
    }

    [Fact(DisplayName = "a body that breaks no rule reaches the action over REST and MCP")]
    public async Task A_valid_body_runs_the_action()
    {
        var answer = await Post(Valid);

        Assert.Equal(200, answer.StatusCode);
        using var doc = JsonDocument.Parse(Call(Valid));
        Assert.False(doc.RootElement.GetProperty("result").TryGetProperty("isError", out _));
    }

    [Theory(DisplayName = "[SEC][UC-024] a request value that holds a placeholder appears nowhere in the REST refusal")]
    [MemberData(nameof(Hostile))]
    public async Task Rest_never_puts_the_request_value_into_the_text(string member, string value, string expected)
    {
        var answer = await Post(With(member, value));

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal($$"""{"error":"{{expected}}"}""", answer.Text);
        Assert.DoesNotContain(value, answer.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-024] a request value that holds a placeholder appears nowhere in the MCP tool error")]
    [MemberData(nameof(Hostile))]
    public void Mcp_never_puts_the_request_value_into_the_text(string member, string value, string expected)
    {
        var error = McpError(With(member, value));

        Assert.Equal(expected, error);
        Assert.DoesNotContain(value, error, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the attributes of the compiled body read back the message and the code written on them")]
    public void The_compiled_attributes_carry_the_texts()
    {
        var payload = Rest.Value.GetType("Probe.Payload")!;

        T Of<T>(string member) where T : Attribute => payload.GetProperty(member)!.GetCustomAttribute<T>()!;

        Assert.Equal(("Give {Name} as {Field}", "need"), (Of<RequiredAttribute>("Name").ErrorMessage, Of<RequiredAttribute>("Name").Code));
        Assert.Equal(("{Field} is no address", "mail"), (Of<EmailAttribute>("Mail").ErrorMessage, Of<EmailAttribute>("Mail").Code));
        Assert.Equal(("{Field} needs {Min} or more", "short"), (Of<MinLengthAttribute>("Code").ErrorMessage, Of<MinLengthAttribute>("Code").Code));
        Assert.Equal(("{Field} holds {Max} at most", "long"), (Of<MaxLengthAttribute>("Tag").ErrorMessage, Of<MaxLengthAttribute>("Tag").Code));
    }
}
