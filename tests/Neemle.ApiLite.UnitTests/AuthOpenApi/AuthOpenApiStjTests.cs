using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiBodySchemaTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiStjTests
{
    internal const string Usings = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;

        """;

    private static readonly BuildProperties Stj = new(new Dictionary<string, string>
    {
        ["build_property.ApiLiteJson"] = "stj",
    });

    internal static IIncrementalGenerator ContextGenerator()
    {
        var root = Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "../../.."));
        var file = Directory.GetFiles(
            Path.Combine(root, "packs/Microsoft.NETCore.App.Ref"), "System.Text.Json.SourceGeneration.dll",
            SearchOption.AllDirectories).Max(StringComparer.Ordinal)!;
        var type = Assembly.LoadFrom(file).GetType("System.Text.Json.SourceGeneration.JsonSourceGenerator", true)!;
        return (IIncrementalGenerator)Activator.CreateInstance(type)!;
    }

    internal static string Application(string options, string types, string read) =>
        Usings + "namespace S {" + types + options
        + " [JsonSerializable(typeof(Body))] public partial class Wire : JsonSerializerContext { }"
        + " [Neemle.ApiLite.ApiController(\"\")] public class C { [Neemle.ApiLite.Post(\"a\")] "
        + "public Task<IResult> Run(Body body) => Task.FromResult(Results.Text(" + read + ")); } }";

    internal static Assembly Built(string source)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Stj", source, GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var run = GeneratorCompileHarness.Run(
            compilation, Stj, new ApiGenerator(), new OpenApiGenerator(), ContextGenerator());
        return GeneratorCompileHarness.EmitAndLoad(run);
    }

    internal static string Listed(Assembly assembly)
    {
        var document = SecOpenApi.Document(assembly);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(Component(document, "Body"));
        return string.Join(",", parsed.RootElement.GetProperty("properties").EnumerateObject()
            .Select(m => m.Name + "=" + m.Value.GetRawText()));
    }

    internal static async Task<string> Posted(Assembly assembly, string body)
    {
        var (status, text) = await Answered(assembly, body);
        Assert.Equal(200, status);
        return text;
    }

    internal static async Task<(int Status, string Text)> Answered(Assembly assembly, string body)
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
        return (answer.StatusCode, answer.Text);
    }

    private const string Text = """{"type":"string"}""";
    private const string Whole = """{"type":"integer"}""";

    private const string Product = "public enum Color { Red, DarkGreen } public class Body { public string "
        + "ProductName { get; set; } public Color Color { get; set; } }";

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj the names and enum form of a body are those the context "
                          + "of the application reads")]
    [InlineData("", "ProductName", "Color", false)]
    [InlineData("[JsonSourceGenerationOptions(WriteIndented = true)]", "ProductName", "Color", false)]
    [InlineData("[JsonSourceGenerationOptions(UseStringEnumConverter = true)]", "ProductName", "Color", true)]
    [InlineData("[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]", "productName", "color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.Unspecified)]",
        "ProductName", "Color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]",
        "productName", "color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]",
        "product_name", "color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseUpper)]",
        "PRODUCT_NAME", "COLOR", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseLower)]",
        "product-name", "color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.KebabCaseUpper)]",
        "PRODUCT-NAME", "COLOR", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, "
        + "PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower)]",
        "product_name", "color", false)]
    [InlineData(
        "[JsonSourceGenerationOptions(Converters = new[] { typeof(JsonStringEnumConverter<Color>) })]",
        "ProductName", "Color", true)]
    [InlineData(
        "[JsonSourceGenerationOptions(Converters = [typeof(JsonStringEnumConverter)])]", "ProductName", "Color", true)]
    [InlineData(
        "[JsonSourceGenerationOptions(Converters = new System.Type[0])]", "ProductName", "Color", false)]
    public async Task The_context_names_the_members(string options, string name, string color, bool strings)
    {
        var assembly = Built(Application(options, Product, "body.ProductName + \"|\" + body.Color"));
        var value = strings ? "\"DarkGreen\"" : "1";

        Assert.Equal(name + "=" + Text + "," + color + "=" + (strings ? Text : Whole), Listed(assembly));
        Assert.Equal(
            "x|DarkGreen", await Posted(assembly, "{\"" + name + "\":\"x\",\"" + color + "\":" + value + "}"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] a context no lookup by name resolves states no policy")]
    public void An_unresolved_context_states_no_policy()
    {
        var source = "namespace S { public class Body { public string ProductName { get; set; } } public abstract "
            + "class Wire<T> : System.Text.Json.Serialization.JsonSerializerContext { protected Wire() : base(null) "
            + "{ } } }" + Controller(("a", "S.Body"));

        var document = Document(source, Stj);

        Assert.Equal(
            """{"type":"object","properties":{"ProductName":{"type":"string"}}}""", Component(document, "Body"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj a null list of converters is no failure of this generator")]
    public void A_null_list_of_converters_is_read_as_none()
    {
        var source = "namespace S { public class Body { public string ProductName { get; set; } } "
            + "[System.Text.Json.Serialization.JsonSourceGenerationOptions(Converters = null)] public abstract "
            + "class Wire : System.Text.Json.Serialization.JsonSerializerContext { protected Wire() : base(null) "
            + "{ } } }" + Controller(("a", "S.Body"));

        var document = Document(source, Stj);

        Assert.Equal(
            """{"type":"object","properties":{"ProductName":{"type":"string"}}}""", Component(document, "Body"));
    }

    private const string Fields = """
        public enum Color { Red, DarkGreen }
        public class Base { public int Number; }
        public class Body : Base
        {
            public string Plain;
            [JsonInclude] public string Marked;
            [JsonInclude][JsonPropertyName("sku_code")] public string Renamed;
            [JsonInclude][JsonIgnore] public string Dropped;
            [JsonInclude][JsonIgnore(Condition = JsonIgnoreCondition.Never)] public string Kept;
            [JsonInclude][Neemle.ApiLite.WireIgnore] public string Secret;
            [JsonInclude][JsonConverter(typeof(JsonStringEnumConverter))] public Color Color;
            public static string Shared;
            public const string Fixed = "f";
            public string Sku { get; set; }
        }
        """;

    private const string Read = "string.Join(\"|\", body.Number, body.Plain, body.Marked, body.Renamed, "
        + "body.Dropped, body.Kept, body.Color, body.Sku)";

    private const string Sent = """
        {"Number":7,"Plain":"p","Marked":"m","sku_code":"r","Dropped":"d","Kept":"k","Color":"DarkGreen","Sku":"s"}
        """;

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] under stj a public field is a member when it carries JsonInclude "
                          + "or the context includes fields")]
    [InlineData("", "Marked,sku_code,Kept,Color,Sku", "0||m|r||k|DarkGreen|s")]
    [InlineData(
        "[JsonSourceGenerationOptions(IncludeFields = true)]", "Number,Plain,Marked,sku_code,Kept,Color,Sku",
        "7|p|m|r||k|DarkGreen|s")]
    public async Task A_field_the_context_reads_is_listed(string options, string listed, string read)
    {
        var assembly = Built(Application(options, Fields, Read));

        Assert.Equal(
            listed, string.Join(",", Listed(assembly).Split(',').Select(member => member.Split('=')[0])));
        Assert.Equal(read, await Posted(assembly, Sent));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under the default path a field is no member")]
    public void A_field_is_no_member_of_the_default_path()
    {
        var document = Document("namespace S { public class Body { [System.Text.Json.Serialization.JsonInclude] "
            + "public string Marked; public string Sku { get; set; } } }" + Controller(("a", "S.Body")));

        Assert.Equal("""{"type":"object","properties":{"sku":{"type":"string"}}}""", Component(document, "Body"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under the default path a declared context changes no name")]
    public void A_declared_context_changes_no_name_of_the_default_path()
    {
        var document = Document("namespace S { public class Body { public string ProductName { get; set; } } "
            + "public abstract class Wire : System.Text.Json.Serialization.JsonSerializerContext { protected Wire() "
            + ": base(null) { } } }" + Controller(("a", "S.Body")));

        Assert.Equal(
            """{"type":"object","properties":{"productName":{"type":"string"}}}""", Component(document, "Body"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj a dictionary of any key type is an object")]
    public async Task A_dictionary_of_any_key_type_is_an_object()
    {
        const string Types = "public enum Color { Red } public class Body { public Dictionary<Guid, int> Owners "
            + "{ get; set; } public IDictionary<int, string> Numbers { get; set; } public "
            + "IReadOnlyDictionary<Color, int> Colors { get; set; } }";
        const string Counted = "body.Owners.Single().Value + \"|\" + body.Numbers[5] + \"|\" "
            + "+ body.Colors[Color.Red]";

        var assembly = Built(Application("", Types, Counted));

        Assert.Equal(
            "Owners={\"type\":\"object\",\"additionalProperties\":{\"type\":\"integer\"}},"
            + "Numbers={\"type\":\"object\",\"additionalProperties\":{\"type\":\"string\"}},"
            + "Colors={\"type\":\"object\",\"additionalProperties\":{\"type\":\"integer\"}}",
            Listed(assembly));
        Assert.Equal("1|five|3", await Posted(
            assembly,
            """{"Owners":{"11111111-1111-1111-1111-111111111111":1},"Numbers":{"5":"five"},"Colors":{"Red":3}}"""));
    }

    private const string Extended = "public class Body { public string Name { get; set; } [JsonExtensionData] "
        + "public Dictionary<string, JsonElement> Rest { get; set; } }";

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under stj the member that takes the unknown names is not listed")]
    public async Task The_extension_data_member_is_left_out()
    {
        var assembly = Built(Application("", Extended, "body.Name + \"|\" + string.Join(\",\", body.Rest.Keys)"));

        Assert.Equal("Name=" + Text, Listed(assembly));
        Assert.Equal("n|extra", await Posted(assembly, """{"Name":"n","extra":1}"""));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] under the default path that member is read and listed")]
    public void The_extension_data_member_stays_on_the_default_path()
    {
        var document = Document(Usings + "namespace S {" + Extended + "}" + Controller(("a", "S.Body")));

        using var parsed = JsonDocument.Parse(Component(document, "Body"));
        Assert.Equal(
            ["name", "rest"],
            parsed.RootElement.GetProperty("properties").EnumerateObject().Select(m => m.Name));
    }
}
