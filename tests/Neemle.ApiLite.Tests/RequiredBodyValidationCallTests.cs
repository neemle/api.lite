using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-4: a REST body's validator call exists exactly when the validation generator writes an overload for the body
// type, whatever the type of the property that carries the rule.
[Trait("Layer", "Unit")]
public sealed class RequiredBodyValidationCallTests
{
    private const string Fixture = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Probe;

        public sealed record GuidBody([property: Required] Guid Id);
        public sealed record IntBody([property: Required] int Count);
        public sealed record NullableBody([property: Required] int? Count);
        public sealed record TextBody([property: Required] string? Name);
        public sealed record PlainBody(string? Note);

        [System.Text.Json.Serialization.JsonSerializable(typeof(GuidBody))]
        [System.Text.Json.Serialization.JsonSerializable(typeof(IntBody))]
        [System.Text.Json.Serialization.JsonSerializable(typeof(NullableBody))]
        [System.Text.Json.Serialization.JsonSerializable(typeof(TextBody))]
        [System.Text.Json.Serialization.JsonSerializable(typeof(PlainBody))]
        public sealed class ProbeJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
        {
            private static readonly System.Text.Json.JsonSerializerOptions Options = new()
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
            };

            public static ProbeJson Default { get; } = new();

            protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

            public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => Options.GetTypeInfo(type);

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<GuidBody> GuidBody =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<GuidBody>)Options.GetTypeInfo(typeof(GuidBody));

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<IntBody> IntBody =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<IntBody>)Options.GetTypeInfo(typeof(IntBody));

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<NullableBody> NullableBody =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<NullableBody>)Options.GetTypeInfo(typeof(NullableBody));

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<TextBody> TextBody =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<TextBody>)Options.GetTypeInfo(typeof(TextBody));

            public System.Text.Json.Serialization.Metadata.JsonTypeInfo<PlainBody> PlainBody =>
                (System.Text.Json.Serialization.Metadata.JsonTypeInfo<PlainBody>)Options.GetTypeInfo(typeof(PlainBody));
        }

        [ApiController("items")]
        public sealed class ItemsController
        {
            [Post("guid")]
            public Task<Outcome<GuidBody>> Guid(GuidBody body) => Task.FromResult(Outcome<GuidBody>.Ok(body));

            [Post("int")]
            public Task<Outcome<IntBody>> Int(IntBody body) => Task.FromResult(Outcome<IntBody>.Ok(body));

            [Post("nullable")]
            public Task<Outcome<NullableBody>> Nullable(NullableBody body) => Task.FromResult(Outcome<NullableBody>.Ok(body));

            [Post("text")]
            public Task<Outcome<TextBody>> Text(TextBody body) => Task.FromResult(Outcome<TextBody>.Ok(body));

            [Post("plain")]
            public Task<Outcome<PlainBody>> Plain(PlainBody body) => Task.FromResult(Outcome<PlainBody>.Ok(body));
        }
        """;

    private const string Validate = "Neemle.ApiLite.Validation.GeneratedValidation.Validate(";

    private static BuildProperties Mode(string mode) => new(new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["build_property.ApiLiteJson"] = mode,
    });

    private static GeneratorCompileHarness.Outcome Generate(string mode) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("RequiredBodyCall", Fixture, GeneratorCompileHarness.PlatformReferences()),
            Mode(mode), new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

    // The statements of one action: from its method header to the next one's.
    private static string Action(string endpoints, string route)
    {
        var flat = GeneratorCompileHarness.Flat(endpoints);
        var at = flat.IndexOf("\"/api/v1/items/" + route + "\"", StringComparison.Ordinal);
        Assert.True(at >= 0, "the generated endpoints do not map items/" + route);
        var next = flat.IndexOf("MapPost(", at + 1, StringComparison.Ordinal);
        return next < 0 ? flat[at..] : flat[at..next];
    }

    private static string Endpoints(GeneratorCompileHarness.Outcome run) => run.Text("ApiLite.Endpoints.g.cs");

    public static TheoryData<string, string> Validated => new()
    {
        { "guid", "Id is required" },
        { "int", "Count is required" },
        { "nullable", "Count is required" },
        { "text", "Name is required" },
    };

    [Theory(DisplayName = "[Required] on a Guid, an int, a nullable value type and a string each makes the endpoint call the generated validator, whose overload exists and compiles")]
    [MemberData(nameof(Validated))]
    public void A_required_property_of_each_kind_emits_the_call(string route, string message)
    {
        var run = Generate("jsonlite");

        var action = Action(Endpoints(run), route);
        Assert.Equal(1, action.Split(Validate).Length - 1);
        Assert.Contains(message, GeneratorCompileHarness.Flat(run.Text("ApiLite.Validators.g.cs")), StringComparison.Ordinal);

        var generated = run.Output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(".g.cs", StringComparison.Ordinal)).ToHashSet();
        var errors = run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree is { } tree && generated.Contains(tree))
            .Select(d => d.Id + " " + d.GetMessage() + " @ " + d.Location.GetLineSpan())
            .ToArray();
        Assert.Empty(errors);
    }

    [Fact(DisplayName = "a body with no validation attribute gets no validator call and no overload")]
    public void A_body_without_a_validation_attribute_emits_no_call()
    {
        var run = Generate("jsonlite");

        Assert.DoesNotContain(Validate, Action(Endpoints(run), "plain"), StringComparison.Ordinal);
        Assert.DoesNotContain("PlainBody", run.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the call is the same statement on the json.lite read path and on the System.Text.Json context path: one tail, no branch on the path")]
    public void The_call_is_identical_on_both_read_paths()
    {
        foreach (var route in new[] { "guid", "int", "nullable", "text" })
        {
            var lite = Action(Endpoints(Generate("jsonlite")), route);
            var context = Action(Endpoints(Generate("stj")), route);

            Assert.Contains("ReadBodyAsync", lite, StringComparison.Ordinal);
            Assert.Contains("ReadFromJsonAsync", context, StringComparison.Ordinal);

            string Tail(string action) => action[action.IndexOf("var __verr", StringComparison.Ordinal)..];
            Assert.Equal(1, lite.Split(Validate).Length - 1);
            Assert.Equal(1, context.Split(Validate).Length - 1);
            Assert.Equal(Tail(lite).Split("MapPost(")[0].Split("return;")[0], Tail(context).Split("MapPost(")[0].Split("return;")[0]);
        }
    }

    [Fact(DisplayName = "a body type is judged by its validation attributes only: an unrelated attribute with an array argument does not stop the generator")]
    public void An_attribute_with_an_array_argument_is_not_a_validation_rule()
    {
        const string source = """
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;

            namespace Probe;

            public sealed class Marked
            {
                public string? A { get; set; }

                [Required] public string? B { get; set; }

                [System.Diagnostics.CodeAnalysis.MemberNotNull("A", "B")]
                public int C { get; set; }
            }

            public sealed class Unmarked
            {
                [System.Diagnostics.CodeAnalysis.MemberNotNull("A", "B")]
                public int C { get; set; }
            }

            [ApiController("marks")]
            public sealed class MarksController
            {
                [Post("marked")]
                public Task<Outcome<Marked>> One(Marked body) => Task.FromResult(Outcome<Marked>.Ok(body));

                [Post("unmarked")]
                public Task<Outcome<Unmarked>> Two(Unmarked body) => Task.FromResult(Outcome<Unmarked>.Ok(body));
            }
            """;

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("RequiredBodyArray", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new ValidationGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));

        var endpoints = GeneratorCompileHarness.Flat(Endpoints(run));
        var unmarked = endpoints.IndexOf("/api/v1/marks/unmarked", StringComparison.Ordinal);
        var marked = endpoints.IndexOf("/api/v1/marks/marked", StringComparison.Ordinal);
        Assert.True(unmarked >= 0 && marked >= 0, "both actions are mapped");
        var (first, second) = marked < unmarked
            ? (endpoints[marked..unmarked], endpoints[unmarked..])
            : (endpoints[marked..], endpoints[unmarked..marked]);
        Assert.Contains(Validate, first, StringComparison.Ordinal);
        Assert.DoesNotContain(Validate, second, StringComparison.Ordinal);
    }

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var run = Generate("jsonlite");
        EndpointRuntimeHarness.AssertNoErrors("jsonlite", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    public static TheoryData<string, string, int, string> Requests => new()
    {
        { "guid", """{"id":"00000000-0000-0000-0000-000000000000"}""", 400, """{"error":"Id is required"}""" },
        { "guid", """{}""", 400, """{"error":"Id is required"}""" },
        { "guid", """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11"}""", 200, """{"id":"0b4f8c55-2d1c-4c7a-9a35-6f2f9d2a7e11"}""" },
        { "int", """{"count":0}""", 400, """{"error":"Count is required"}""" },
        { "int", """{"count":3}""", 200, """{"count":3}""" },
        { "nullable", """{}""", 400, """{"error":"Count is required"}""" },
        { "nullable", """{"count":0}""", 400, """{"error":"Count is required"}""" },
        { "nullable", """{"count":3}""", 200, """{"count":3}""" },
        { "text", """{"name":" "}""", 400, """{"error":"Name is required"}""" },
        { "text", """{"name":"bolt"}""", 200, """{"name":"bolt"}""" },
        { "plain", """{}""", 200, """{"note":null}""" },
    };

    [Theory(DisplayName = "the built endpoint refuses an empty Guid, a zero, an absent nullable and a blank string with 400 and the property's message, and lets a present value through")]
    [MemberData(nameof(Requests))]
    public async Task The_endpoint_enforces_the_required_property(string route, string json, int status, string expected)
    {
        var sp = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(Built.Value, "/api/v1/items/" + route, sp, 5);

        var answer = await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>(), ctx =>
        {
            ctx.Request.Method = "POST";
            ctx.Request.ContentType = "application/json";
            ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        });

        Assert.Equal(status, answer.StatusCode);
        Assert.Equal(expected, answer.Text);
    }
}
