using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationNestedCollectionRestNameTests
{
    private const string Source = """
        namespace F
        {
            public class Entry
            {
                [Required(ErrorMessage = "{Field} is needed"), JsonPropertyName("zip_code")]
                public string PostalCode { get; set; } = "";
            }
            public class Order { [Valid, JsonPropertyName("the_items")] public List<Entry>? TheItems { get; set; } }
            public class Plain { [Valid] public Entry[]? Entries { get; set; } }
            public class Maybe { [Valid] public Optional<List<Entry>> Entries { get; set; } }
            public class Bare { [Required] public string Code { get; set; } = ""; }
            public class Quiet
            {
                [Valid, JsonPropertyName("bare_ones")] public IReadOnlyList<Bare>? BareOnes { get; set; }
            }
            [ApiController("")]
            public class C
            {
                [Post("o")] public Task<IResult> O(Order body) => Task.FromResult(Results.Ok());
                [Post("p")] public Task<IResult> P(Plain body) => Task.FromResult(Results.Ok());
                [Post("m")] public Task<IResult> M(Maybe body) => Task.FromResult(Results.Ok());
                [Post("q")] public Task<IResult> Q(Quiet body) => Task.FromResult(Results.Ok());
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => AuthOpenApiRuntime.Build(Source));

    private static object Make(string type, params (string Member, object? Value)[] values)
    {
        var clr = Built.Value.GetType("F." + type)!;
        var made = Activator.CreateInstance(clr)!;
        foreach (var (member, value) in values) clr.GetProperty(member)!.SetValue(made, value);
        return made;
    }

    private static object Entries(params string[] codes)
    {
        var type = Built.Value.GetType("F.Entry")!;
        var list = Activator.CreateInstance(typeof(List<>).MakeGenericType(type))!;
        var add = list.GetType().GetMethod("Add")!;
        foreach (var code in codes) add.Invoke(list, [Make("Entry", ("PostalCode", code))]);
        return list;
    }

    private static object Third() => Make("Order", ("TheItems", Entries("a", "b", "")));

    private static string? Validate(string name, object instance) => (string?)Built.Value
        .GetType("Neemle.ApiLite.Validation.GeneratedValidation")!.GetMethod(name, [instance.GetType()])!
        .Invoke(null, [instance]);

    [Fact(DisplayName = "[UC-025] the MCP validator names the list with the MCP name and the REST validator with the "
                        + "REST name, the index between them and the member")]
    public void Each_validator_names_the_list_with_its_own_scheme()
    {
        var order = Third();

        Assert.Equal("theItems[2].postalCode is needed", Validate("Validate", order));
        Assert.Equal("the_items[2].zip_code is needed", Validate("ValidateRest", order));
    }

    [Theory(DisplayName = "[UC-025] a REST body is refused with the REST path of its third element")]
    [InlineData("o", "{\"the_items\":[{\"zip_code\":\"a\"},{\"zip_code\":\"b\"},{}]}",
        "{\"error\":\"the_items[2].zip_code is needed\"}")]
    [InlineData("p", "{\"entries\":[{},{\"zip_code\":\"b\"}]}", "{\"error\":\"entries[0].zip_code is needed\"}")]
    [InlineData("m", "{\"entries\":[{\"zip_code\":\"b\"},{}]}", "{\"error\":\"entries[1].zip_code is needed\"}")]
    [InlineData("q", "{\"bare_ones\":[{\"code\":\"b\"},{}]}", "{\"error\":\"Code is required\"}")]
    public async Task A_rest_body_is_refused_with_the_rest_path(string route, string body, string answer)
    {
        Assert.Equal((400, answer), await AuthOpenApiRuntime.Call(Built.Value, route, "POST", body));
    }

    [Theory(DisplayName = "[UC-025] a body whose list is absent, null, empty or valid reaches the action")]
    [InlineData("o", "{}")]
    [InlineData("o", "{\"the_items\":null}")]
    [InlineData("o", "{\"the_items\":[]}")]
    [InlineData("p", "{\"entries\":[{\"zip_code\":\"z\"}]}")]
    [InlineData("m", "{\"entries\":[]}")]
    public async Task A_valid_body_reaches_the_action(string route, string body)
    {
        Assert.Equal(200, (await AuthOpenApiRuntime.Call(Built.Value, route, "POST", body)).Status);
    }

    private static JsonElement Schemas(
        string source, BuildProperties? properties = null, string declarations = "", bool stj = false)
    {
        var text = AuthOpenApiRuntime.Generate(source, stj, declarations, properties).Text("ApiLite.OpenApi.g.cs");
        var marker = "public const string Schemas = \"";
        var start = text.IndexOf(marker, StringComparison.Ordinal) + marker.Length;
        var end = text.IndexOf("\";", start, StringComparison.Ordinal);
        var json = text[start..end].Replace("\\\"", "\"").Replace("\\\\", "\\");
        return JsonDocument.Parse("{" + json + "}").RootElement;
    }

    private static string Published(JsonElement schemas, string body, string member)
    {
        var property = schemas.GetProperty(body).GetProperty("properties").GetProperty(member);
        Assert.Equal("array", property.GetProperty("type").GetString());
        var reference = property.GetProperty("items").GetProperty("$ref").GetString()!;
        var element = schemas.GetProperty(reference[(reference.LastIndexOf('/') + 1)..]);
        return member + "[i]." + element.GetProperty("properties").EnumerateObject().Single().Name;
    }

    [Fact(DisplayName = "[UC-026] [APIL-110 F5] the path of a list element is the key path the OpenAPI schema "
                        + "publishes: member, array items, member")]
    public void The_rest_path_is_the_published_key_path()
    {
        var schemas = Schemas(Source);
        var order = Third();
        var validator = Regex.Replace(Validate("ValidateRest", order)!, @"\[\d+\]", "[i]");

        Assert.Equal("the_items[i].zip_code", Published(schemas, "Order", "the_items"));
        Assert.StartsWith(Published(schemas, "Order", "the_items"), validator, StringComparison.Ordinal);
        Assert.Equal("entries[i].zip_code", Published(schemas, "Plain", "entries"));
    }

    [Fact(DisplayName = "[UC-026] [APIL-110 F5] the MCP validator keeps the C# camel name, so it names a renamed "
                        + "member otherwise than the schema does (the L01 stated limit)")]
    public void The_mcp_name_of_a_renamed_member_is_the_stated_limit()
    {
        var order = Make("Order", ("TheItems", Entries("")));
        var published = Published(Schemas(Source), "Order", "the_items");

        Assert.NotEqual(published, Regex.Replace(Validate("Validate", order)!, @"\[\d+\]", "[i]")[..published.Length]);
    }

    [Fact(DisplayName = "[UC-026] [APIL-110 F5] under the declared-name policy the REST path and the key path agree")]
    public void The_rest_path_follows_the_declared_naming_policy()
    {
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteJson"] = "jsonlite",
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var source = "namespace F { public class Entry { [Required(ErrorMessage = \"{Field} is needed\")] "
            + "public string PostalCode { get; set; } = \"\"; } public class Order { [Valid] "
            + "public List<Entry>? TheItems { get; set; } } [ApiController(\"\")] public class C { "
            + "[Post(\"o\")] public Task<IResult> O(Order body) => Task.FromResult(Results.Ok()); } }";
        var assembly = AuthOpenApiRuntime.Build(source, properties: properties);

        Assert.Equal("TheItems[i].PostalCode", Published(Schemas(source, properties), "Order", "TheItems"));
        Assert.NotNull(assembly);
    }

    private const string Plain = """
        namespace F
        {
            public class Entry
            {
                [Required(ErrorMessage = "{Field} is needed")] public string PostalCode { get; set; } = "";
            }
            public class Order { [Valid] public List<Entry>? TheItems { get; set; } }
            [ApiController("")]
            public class C { [Post("o")] public Task<IResult> O(Order body) => Task.FromResult(Results.Ok()); }
        }
        """;

    private const string Web =
        "namespace F { [JsonSerializable(typeof(Order))] "
        + "[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)] "
        + "public partial class Wire : JsonSerializerContext { } }";

    private const string Declared =
        "namespace F { [JsonSerializable(typeof(Order))] public partial class Wire : JsonSerializerContext { } }";

    [Theory(DisplayName = "[UC-026] [APIL-110 F5] under the stj context the REST path of an element is the key path "
                          + "its naming policy publishes")]
    [InlineData(Web, "theItems[0].postalCode is needed", "theItems[i].postalCode")]
    [InlineData(Declared, "TheItems[0].PostalCode is needed", "TheItems[i].PostalCode")]
    public async Task The_rest_path_follows_the_stj_naming_policy(string context, string message, string published)
    {
        var assembly = AuthOpenApiRuntime.Build(Plain, stj: true, declarations: context);
        var order = assembly.GetType("F.Order")!;
        var entry = assembly.GetType("F.Entry")!;
        var list = Activator.CreateInstance(typeof(List<>).MakeGenericType(entry))!;
        var add = list.GetType().GetMethod("Add")!;
        add.Invoke(list, [Activator.CreateInstance(entry, null)]);
        var body = Activator.CreateInstance(order)!;
        order.GetProperty("TheItems")!.SetValue(body, list);

        var validation = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!;
        var rest = validation.GetMethod("ValidateRest", [order]) ?? validation.GetMethod("Validate", [order]);
        var refused = (string?)rest!.Invoke(null, [body]);

        Assert.Equal(message, refused);
        var schemas = Schemas(Plain, declarations: context, stj: true);
        var member = published[..published.IndexOf('[')];
        Assert.Equal(published, Published(schemas, "Order", member));
        Assert.Equal(400, (await AuthOpenApiRuntime.Call(
            assembly, "o", "POST", "{\"" + member + "\":[{}]}")).Status);
    }
}
