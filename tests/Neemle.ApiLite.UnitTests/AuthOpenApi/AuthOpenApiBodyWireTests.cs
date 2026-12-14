using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodyWireTests
{
    private const string Echo = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using System.Text.Json.Serialization;
        namespace Agree
        {
            public enum Color { Red, DarkGreen }
            [JsonConverter(typeof(JsonStringEnumConverter))] public enum Size { Small, ExtraLarge }
            public class Body
            {
                public Color Color { get; set; }
                public Size Size { get; set; }
                [JsonPropertyName("sku_code")] public string Sku { get; set; }
                [Neemle.ApiLite.WireIgnore] public string Secret { get; set; }
                public string URLValue { get; set; }
            }
            [Neemle.ApiLite.ApiController("")]
            public class C
            {
                [Neemle.ApiLite.Post("echo")]
                public Task<IResult> Run(Body body) => Task.FromResult(Results.Text(
                    body.Color + "|" + body.Size + "|" + body.Sku + "|" + body.Secret + "|" + body.URLValue));
            }
        }
        """;

    private static async Task<string> Posted(System.Reflection.Assembly assembly, string body)
    {
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = Assert.Single(EndpointRuntimeHarness.Endpoints(assembly, services));
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(), context =>
            {
                context.Request.Method = "POST";
                context.Request.ContentType = "application/json";
                context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
            });
        Assert.Equal(200, answer.StatusCode);
        return answer.Text;
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a body written with the documented names and enum form is read by "
                          + "the handler, whatever the codec's naming and enum style")]
    [InlineData(
        "", "", "color:integer,size:string,sku_code:string,urlValue:string",
        """{"color":1,"size":"ExtraLarge","sku_code":"s","secret":"z","urlValue":"u"}""")]
    [InlineData(
        "", "String", "color:string,size:string,sku_code:string,urlValue:string",
        """{"color":"DarkGreen","size":"ExtraLarge","sku_code":"s","secret":"z","urlValue":"u"}""")]
    [InlineData(
        "AsDeclared", "", "Color:integer,Size:string,sku_code:string,URLValue:string",
        """{"Color":1,"Size":"ExtraLarge","sku_code":"s","Secret":"z","URLValue":"u"}""")]
    public async Task The_documented_body_is_read(string naming, string style, string documented, string body)
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteNaming"] = naming,
            ["build_property.JsonLiteEnumStyle"] = style,
        });
        var compilation = GeneratorCompileHarness.Compile(
            "Agree", Echo, GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new ApiGenerator(), new JsonCodecGenerator(), new OpenApiGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);

        using var parsed = JsonDocument.Parse(Component(SecOpenApi.Document(assembly), "Body"));
        var members = parsed.RootElement.GetProperty("properties").EnumerateObject();

        Assert.Equal(documented, string.Join(",", members.Select(m => m.Name + ":" + m.Value.GetProperty("type"))));
        Assert.Equal("DarkGreen|ExtraLarge|s||u", await Posted(assembly, body));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under the stj path the codec's naming and enum settings and "
                        + "json.lite's enum marker do not reach the document")]
    public void The_stj_path_follows_system_text_json()
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteJson"] = "stj",
            ["build_property.JsonLiteNaming"] = "AsDeclared",
            ["build_property.JsonLiteEnumStyle"] = "String",
        });
        const string Source = """
            namespace S
            {
                public enum Color { Red }
                public class Body
                {
                    public byte[] Blob { get; set; }
                    public System.Collections.Generic.HashSet<int> Set { get; set; }
                    public System.Uri Link { get; set; }
                    public Color Color { get; set; }
                    [Neemle.JsonLite.JsonLiteStringEnum] public Color Marked { get; set; }
                    [Neemle.JsonLite.JsonLiteName("lite")] public int Named { get; set; }
                }
            }
            """;

        var document = Document(Source + Controller(("a", "S.Body")), properties);

        using var parsed = JsonDocument.Parse(Component(document, "Body"));
        var members = parsed.RootElement.GetProperty("properties").EnumerateObject();
        Assert.Equal(
            [
                """blob={"type":"string"}""", """set={"type":"array","items":{"type":"integer"}}""",
                """link={"type":"string"}""", """color={"type":"integer"}""", """marked={"type":"integer"}""",
                """named={"type":"integer"}""",
            ],
            members.Select(m => m.Name + "=" + m.Value.GetRawText()));
    }

    private static string Order(string space, string member) =>
        "namespace " + space + " { public class Line { public string " + member + " { get; set; } } public class "
        + "Order { public Line Line { get; set; } } }";

    private static string Merged(params (string Space, string Source)[] modules)
    {
        var document = "";
        Isolated(() =>
        {
            foreach (var (space, source) in modules)
            {
                var compilation = GeneratorCompileHarness.Compile(
                    space, source + Controller((space, space + ".Order")),
                    GeneratorCompileHarness.PlatformReferences(), nullable: false);
                var run = GeneratorCompileHarness.Run(
                    compilation, new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
                var assembly = GeneratorCompileHarness.EmitAndLoad(run);
                RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            }

            var routes = Build(_ => { });
            routes.MapApiLite();
            document = Served(routes).GetAwaiter().GetResult();
        });
        return document;
    }

    private static string[] Reached(string document, params string[] routes) =>
    [
        .. routes.Select(route =>
        {
            var order = Request(document, route).Split('/')[^1].TrimEnd('"', '}');
            var line = Component(document, order).Split("#/components/schemas/")[1].Split('"')[0];
            return order + ">" + line;
        }),
    ];

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] two assemblies with one shape whose nested types differ give two "
                        + "schemas, and a third equal to the second takes its names")]
    public void Nested_differences_split_the_holder()
    {
        var document = Merged(
            ("One", Order("One", "Sku")), ("Two", Order("Two", "Email")), ("Three", Order("Three", "Email")));

        Assert.Equal(["Order>Line", "Order_2>Line_2", "Order_2>Line_2"], Reached(document, "/One", "/Two", "/Three"));
        Assert.Equal(["Order", "Line", "Order_2", "Line_2"], Names(document));
        Assert.Contains("\"email\"", Component(document, "Line_2"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] identical nested shapes of two assemblies are written once")]
    public void Identical_graphs_are_written_once()
    {
        var document = Merged(("One", Order("One", "Sku")), ("Two", Order("Two", "Sku")));

        Assert.Equal(["Order>Line", "Order>Line"], Reached(document, "/One", "/Two"));
        Assert.Equal(["Order", "Line"], Names(document));
    }

    private static string Ring(string space, string leaf) =>
        "namespace " + space + " { public class Order { public Back Next { get; set; } } public class Back { "
        + "public Order Again { get; set; } public Leaf Leaf { get; set; } } public class Leaf { public string "
        + leaf + " { get; set; } } }";

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a difference behind a cycle splits every type that reaches it")]
    public void A_difference_behind_a_cycle_is_found()
    {
        var document = Merged(("One", Ring("One", "Sku")), ("Two", Ring("Two", "Email")));

        Assert.Equal(["Order>Back", "Order_2>Back_2"], Reached(document, "/One", "/Two"));
        Assert.Equal(["Order", "Back", "Leaf", "Order_2", "Back_2", "Leaf_2"], Names(document));
    }
}
