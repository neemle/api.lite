using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-119 AC 8 and AC 12: what the document states is what the endpoint refuses.
[Trait("Layer", "Integration")]
public sealed class ValidationOpenApiBodyTests
{
    private const string Source = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Shop
        {
            public sealed record Line([property: Maximum(10)] int Qty = 0);

            public sealed record Order(
                [property: Maximum(10)] int Count = 0,
                [property: OneOf("a", "b")] string? Kind = null,
                [property: Pattern("^x+$")] string? Code = null,
                [property: MaxLength(3)] string? Short = null,
                [property: Maximum(5, Exclusive = true)] int Rank = 0,
                [property: Valid] Line? Item = null);

            public sealed record Seen(string Result);

            // The generator reads a context's naming from this attribute, so it states what the options below do.
            [System.Text.Json.Serialization.JsonSourceGenerationOptions(
                PropertyNamingPolicy = System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
            [System.Text.Json.Serialization.JsonSerializable(typeof(Order))]
            [System.Text.Json.Serialization.JsonSerializable(typeof(Seen))]
            public sealed class ShopJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                private static readonly System.Text.Json.JsonSerializerOptions Options = new()
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                    TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
                };

                public static ShopJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(System.Type type) =>
                    Options.GetTypeInfo(type);

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Order> Order =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Order>)Options.GetTypeInfo(typeof(Order));

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Seen> Seen =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Seen>)Options.GetTypeInfo(typeof(Seen));
            }

            [ApiController("orders")]
            public sealed class OrdersController
            {
                [Post("one")]
                public Task<Outcome<Seen>> Create(Order body) => Task.FromResult(Outcome<Seen>.Ok(new Seen("kept")));
            }
        }
        """;

    private static Assembly Build(string published) => AsTypedFixture.Load(
        "Shop", Source, [("build_property.ApiLitePublishValidation", published)], new ApiGenerator(),
        new ValidationGenerator(), new OpenApiGenerator(), new JsonCodecGenerator());

    private static readonly Lazy<Assembly> Default = new(() => Build("false"));

    private static readonly Lazy<Assembly> Published = new(() => Build("true"));

    // The same source on the System.Text.Json context path.
    private static readonly Lazy<Assembly> ContextPath = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("Shop", Source, GeneratorCompileHarness.PlatformReferences()),
            new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.ApiLiteJson"] = "stj",
            }),
            new ApiGenerator(), new ValidationGenerator(), new OpenApiGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static JsonElement Order(Assembly assembly, string version = "3.0.3", string component = "Order")
    {
        var fragments = assembly.GetTypes().Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        string Constant(string name) => (string)fragments.GetField(name)!.GetRawConstantValue()!;
        using var document = JsonDocument.Parse(OpenApiDocument.Compose(
            new OpenApiInfo("t", "1", version), Constant("Paths"), Constant("Schemas"), []));
        return document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty(component)
            .GetProperty("properties").Clone();
    }

    private static async Task<int> Post(Assembly assembly, string json)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.EndpointFor(assembly, "/api/v1/orders/one", services, 1);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), context =>
            {
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
            });
        return answer.StatusCode;
    }

    [Fact(DisplayName = "[SEC][UC-026] the served document states the bounds, set and pattern, and the length only on "
                        + "opt-in")]
    public void The_document_states_the_rules()
    {
        var order = Order(Default.Value);

        Assert.Equal(10, order.GetProperty("count").GetProperty("maximum").GetInt32());
        Assert.Equal("""["a","b"]""", order.GetProperty("kind").GetProperty("enum").GetRawText());
        Assert.Equal("^x+$", order.GetProperty("code").GetProperty("pattern").GetString());
        Assert.False(order.GetProperty("short").TryGetProperty("maxLength", out _));
        Assert.Equal(3, Order(Published.Value).GetProperty("short").GetProperty("maxLength").GetInt32());
    }

    [Theory(DisplayName = "[SEC][UC-026] a value inside a published keyword is taken and one outside it is a 400")]
    [InlineData("""{"count":10}""", 200)]
    [InlineData("""{"count":11}""", 400)]
    [InlineData("""{"kind":"b"}""", 200)]
    [InlineData("""{"kind":"c"}""", 400)]
    [InlineData("""{"code":"xx"}""", 200)]
    [InlineData("""{"code":"xy"}""", 400)]
    [InlineData("""{"short":"abc"}""", 200)]
    [InlineData("""{"short":"abcd"}""", 400)]
    [InlineData("""{"rank":4}""", 200)]
    [InlineData("""{"rank":5}""", 400)]
    public async Task The_endpoint_refuses_what_the_document_excludes(string body, int status)
    {
        Assert.Equal(status, await Post(Default.Value, body));
        Assert.Equal(status, await Post(Published.Value, body));
    }

    [Fact(DisplayName = "[UC-026] composed as 3.1 the served document states an exclusive bound as the bound itself")]
    public void The_document_composed_as_3_1()
    {
        var older = Order(Default.Value).GetProperty("rank");
        var newer = Order(Default.Value, "3.1.0").GetProperty("rank");

        Assert.Equal(5, older.GetProperty("maximum").GetInt32());
        Assert.True(older.GetProperty("exclusiveMaximum").GetBoolean());
        Assert.Equal(5, newer.GetProperty("exclusiveMaximum").GetInt32());
        Assert.False(newer.TryGetProperty("maximum", out _));
    }

    [Fact(DisplayName = "[SEC][UC-026] on the System.Text.Json path the keyword is published and the request outside "
                        + "it is a 400")]
    public async Task The_context_path_agrees_with_its_document()
    {
        Assert.Equal(10, Order(ContextPath.Value).GetProperty("count").GetProperty("maximum").GetInt32());
        Assert.Equal(200, await Post(ContextPath.Value, """{"count":10}"""));
        Assert.Equal(400, await Post(ContextPath.Value, """{"count":11}"""));
    }

    [Fact(DisplayName = "[SEC][UC-026] on the System.Text.Json path a [Valid] component publishes its keyword and the "
                        + "request outside it is a 400")]
    public async Task The_context_path_agrees_on_a_nested_component()
    {
        var line = Order(ContextPath.Value, component: "Line");

        Assert.Equal(10, line.GetProperty("qty").GetProperty("maximum").GetInt32());
        Assert.Equal(200, await Post(ContextPath.Value, """{"item":{"qty":10}}"""));
        Assert.Equal(400, await Post(ContextPath.Value, """{"item":{"qty":11}}"""));
    }
}
