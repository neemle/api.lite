using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationMessageSafetyEmitTests
{
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record Item(
            [property: Required] Guid Id,
            [property: Email] string? Mail,
            [property: MinLength(3)] string? Code,
            [property: MaxLength(5)] string? Tag);

        public sealed record Free(string? Note);

        [ApiController("items")]
        public sealed class ItemsController
        {
            [Post("one")]
            public Task<Outcome<Item>> Create(Item body) => Task.FromResult(Outcome<Item>.Ok(body));

            [Post("free")]
            public Task<Outcome<Free>> Plain(Free body) => Task.FromResult(Outcome<Free>.Ok(body));
        }
        """;

    private const string ErrorBodyCall = "global::Neemle.ApiLite.ValidationResponse.ErrorBody(__verr)";

    private const string ValidatorCall = "var __verr = global::Neemle.ApiLite.Validation.GeneratedValidation.Validate(body);";

    private static readonly BuildProperties JsonLite = new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = "jsonlite",
    });

    private static GeneratorCompileHarness.Outcome Generate() =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("MessageSafetyEmit", Fixture, GeneratorCompileHarness.PlatformReferences()),
            JsonLite, new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Run = new(Generate);

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        EndpointRuntimeHarness.AssertNoErrors("generator", Run.Value.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(Run.Value);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static string Action(string route)
    {
        var flat = GeneratorCompileHarness.Flat(Run.Value.Text(EndpointRuntimeHarness.EndpointsFile));
        var at = flat.IndexOf(route, StringComparison.Ordinal);
        Assert.True(at >= 0, "the generated endpoints do not map " + route);
        var next = flat.IndexOf("MapPost(", at + 1, StringComparison.Ordinal);
        return next < 0 ? flat[at..] : flat[at..next];
    }

    [Fact(DisplayName = "[SEC][UC-024] the generated REST handler of a validated body writes the validator's message through ValidationResponse.ErrorBody and does not build the body by concatenation")]
    public void The_validated_handler_passes_the_message_through_the_escaper()
    {
        var action = Action("\"/api/v1/items/one\"");

        Assert.Equal(1, action.Split(ErrorBodyCall).Length - 1);
        Assert.Equal(1, action.Split("ValidationResponse.ErrorBody(").Length - 1);
        Assert.Contains(ValidatorCall, action, StringComparison.Ordinal);
        Assert.True(
            action.IndexOf(ValidatorCall, StringComparison.Ordinal) < action.IndexOf(ErrorBodyCall, StringComparison.Ordinal),
            "the escaper is called with the validator's result, after it was read");
        Assert.DoesNotContain("__verr +", action, StringComparison.Ordinal);
        Assert.DoesNotContain("+ __verr", action, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-024] a body with no validation rule gets no escaper call")]
    public void An_unvalidated_handler_has_no_escaper_call()
    {
        Assert.DoesNotContain("ValidationResponse", Action("\"/api/v1/items/free\""), StringComparison.Ordinal);
    }

    public static TheoryData<string, string> DefaultMessages => new()
    {
        { """{"id":"00000000-0000-0000-0000-000000000000","mail":"a@b.co","code":"abc","tag":"ab"}""", """{"error":"Id is required"}""" },
        { """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","mail":"nobody","code":"abc","tag":"ab"}""", """{"error":"Mail must be a valid email"}""" },
        { """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","mail":"a@b.co","code":"ab","tag":"ab"}""", """{"error":"Code must be at least 3 characters"}""" },
        { """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","mail":"a@b.co","code":"abc","tag":"abcdef"}""", """{"error":"Tag must be at most 5 characters"}""" },
    };

    [Theory(DisplayName = "[SEC][UC-024] the default messages of the four rules reach the client as the bytes they had before the escaper")]
    [MemberData(nameof(DefaultMessages))]
    public async Task The_default_message_bytes_are_unchanged(string json, string expected)
    {
        var answer = await Post("/api/v1/items/one", json);

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal(expected, answer.Text);
        Assert.Equal(Encoding.UTF8.GetBytes(expected), answer.Body);
    }

    [Fact(DisplayName = "[SEC][UC-024] request data never reaches the refusal body: a hostile value in a rejected member is not echoed")]
    public async Task A_hostile_request_value_is_not_echoed()
    {
        const string hostile = "\\\"},{\\\"x\\\":\\\"y";

        var answer = await Post(
            "/api/v1/items/one",
            "{\"id\":\"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11\",\"mail\":\"" + hostile + "\",\"code\":\"abc\",\"tag\":\"ab\"}");

        Assert.Equal(400, answer.StatusCode);
        Assert.Equal("{\"error\":\"Mail must be a valid email\"}", answer.Text);
        Assert.DoesNotContain("},{", answer.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-024] a valid body passes the validated handler and the escaper is not reached")]
    public async Task A_valid_body_passes()
    {
        var answer = await Post(
            "/api/v1/items/one", """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11","mail":"a@b.co","code":"abc","tag":"ab"}""");

        Assert.Equal(200, answer.StatusCode);
    }

    private static async Task<EndpointRuntimeHarness.Captured> Post(string route, string json)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Built.Value, route, sp, 2);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });
    }
}
