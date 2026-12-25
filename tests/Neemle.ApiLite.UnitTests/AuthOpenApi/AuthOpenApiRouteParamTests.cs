using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiRouteParamTests
{
    private const string Source = """
        namespace R
        {
            [ApiController("")]
            public class C
            {
                [Get("i/{id}")] public Task<IResult> I(int id) => Task.FromResult(Results.Text("i" + id));
                [Get("l/{id}")] public Task<IResult> L(long id) => Task.FromResult(Results.Text("l" + id));
                [Get("b/{id}")] public Task<IResult> B(bool id) => Task.FromResult(Results.Text("b" + id));
                [Get("d/{id}")] public Task<IResult> D(double id) =>
                    Task.FromResult(Results.Text("d" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                [Get("m/{id}")] public Task<IResult> M(decimal id) =>
                    Task.FromResult(Results.Text("m" + id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                [Get("t/{id}")] public Task<IResult> T(DateTime id) => Task.FromResult(Results.Text("t" + id.Year));
                [Get("o/{id}")] public Task<IResult> O(DateOnly id) => Task.FromResult(Results.Text("o" + id.Year));
                [Get("g/{id}")] public Task<IResult> G(Guid id) => Task.FromResult(Results.Text("g" + id));
                [Get("n/{id}")] public Task<IResult> N(int? id) =>
                    Task.FromResult(Results.Text("n" + (id?.ToString() ?? "null")));
                [Get("h/{id}")] public Task<IResult> H(Guid? id) =>
                    Task.FromResult(Results.Text("h" + (id?.ToString() ?? "null")));
                [Get("s/{id}")] public Task<IResult> S(string id) => Task.FromResult(Results.Text("s" + id));
                [Get("w/{id}")] public Task<IResult> W([ApiParam("the id")] int id) =>
                    Task.FromResult(Results.Text("w"));
                [Get("z/{id}")] public Task<IResult> Z() => Task.FromResult(Results.Text("z"));
            }
        }
        """;

    private static readonly Lazy<Assembly> Host = new(() => AuthOpenApiRuntime.Build(Source));

    private const string Guid1 = "11111111-1111-1111-1111-111111111111";

    private static string Refused(string name, string type) =>
        "{\"error\":\"route parameter '" + name + "' must be a valid " + type + "\"}";

    [Theory(DisplayName = "[UC-030] [APIL-131 D7] a route parameter of a query-bindable type is parsed with the query "
                          + "rules, and a value that does not parse answers 400 before the action runs")]
    [InlineData("i/{id}", "7", 200, "i7")]
    [InlineData("i/{id}", "-7", 200, "i-7")]
    [InlineData("i/{id}", "x", 400, "int")]
    [InlineData("i/{id}", "7.5", 400, "int")]
    [InlineData("i/{id}", "", 400, "int")]
    [InlineData("l/{id}", "9999999999", 200, "l9999999999")]
    [InlineData("l/{id}", "x", 400, "long")]
    [InlineData("b/{id}", "true", 200, "bTrue")]
    [InlineData("b/{id}", "yes", 400, "bool")]
    [InlineData("d/{id}", "1.5", 200, "d1.5")]
    [InlineData("d/{id}", "x", 400, "double")]
    [InlineData("m/{id}", "2.50", 200, "m2.50")]
    [InlineData("m/{id}", "x", 400, "decimal")]
    [InlineData("t/{id}", "2026-12-15T10:00:00Z", 200, "t2026")]
    [InlineData("t/{id}", "x", 400, "datetime")]
    [InlineData("o/{id}", "2026-12-15", 200, "o2026")]
    [InlineData("o/{id}", "x", 400, "dateonly")]
    [InlineData("g/{id}", Guid1, 200, "g" + Guid1)]
    [InlineData("g/{id}", "abc", 400, "guid")]
    [InlineData("g/{id}", "", 400, "guid")]
    [InlineData("s/{id}", "anything", 200, "sanything")]
    public async Task A_route_parameter_is_parsed_by_its_type(string route, string value, int status, string expected)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Host.Value, route,
            options: new AuthOpenApiRuntime.CallOptions(new Dictionary<string, string> { ["id"] = value }));

        Assert.Equal(status, answer.Status);
        Assert.Equal(status == 200 ? expected : Refused("id", expected), answer.Text);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D7] a nullable route parameter is null for an empty value and reads "
                          + "a value that parses, and the action runs")]
    [InlineData("n/{id}", "", "nnull")]
    [InlineData("n/{id}", "5", "n5")]
    [InlineData("h/{id}", Guid1, "h" + Guid1)]
    public async Task A_nullable_route_parameter_is_null_when_it_is_empty(string route, string value, string text)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Host.Value, route,
            options: new AuthOpenApiRuntime.CallOptions(new Dictionary<string, string> { ["id"] = value }));

        Assert.Equal((200, text), answer);
    }

    [Theory(DisplayName = "[UC-030] [APIL-207 AC13] a nullable route parameter answers 400 for a value that does not "
                          + "parse, before the action runs")]
    [InlineData("n/{id}", "x", "int")]
    [InlineData("h/{id}", "abc", "guid")]
    public async Task A_nullable_route_parameter_that_does_not_parse_is_refused(string route, string value, string type)
    {
        var answer = await AuthOpenApiRuntime.Call(
            Host.Value, route,
            options: new AuthOpenApiRuntime.CallOptions(new Dictionary<string, string> { ["id"] = value }));

        Assert.Equal((400, Refused("id", type)), answer);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 D7] a route token the request does not carry is read as empty: 400 for a "
                        + "required parameter, null for a nullable one")]
    public async Task An_absent_route_value_is_empty()
    {
        Assert.Equal((400, Refused("id", "int")), await AuthOpenApiRuntime.Call(Host.Value, "i/{id}"));
        Assert.Equal((200, "nnull"), await AuthOpenApiRuntime.Call(Host.Value, "n/{id}"));
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D7] the document states the type of a route parameter")]
    [InlineData("/i/{id}", "integer")]
    [InlineData("/l/{id}", "integer")]
    [InlineData("/b/{id}", "boolean")]
    [InlineData("/d/{id}", "number")]
    [InlineData("/m/{id}", "number")]
    [InlineData("/t/{id}", "string")]
    [InlineData("/g/{id}", "string")]
    [InlineData("/n/{id}", "integer")]
    [InlineData("/s/{id}", "string")]
    [InlineData("/z/{id}", "string")]
    [InlineData("/w/{id}", "integer")]
    public void The_document_states_the_type(string path, string type)
    {
        var document = SecOpenApi.Document(Host.Value);
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
        using var parsed = JsonDocument.Parse(document);
        var parameter = parsed.RootElement.GetProperty("paths").GetProperty(path).GetProperty("get")
            .GetProperty("parameters")[0];

        Assert.Equal("path", parameter.GetProperty("in").GetString());
        Assert.Equal(type, parameter.GetProperty("schema").GetProperty("type").GetString());
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 D7] a declared model route token with a Guid, int or long id answers 400 "
                          + "for an id that does not parse, before the model is asked")]
    [InlineData("Guid", "abc", "guid")]
    [InlineData("int", "abc", "int")]
    [InlineData("long", "abc", "long")]
    public async Task A_model_route_token_that_does_not_parse_is_refused(string idType, string value, string kind)
    {
        var declarations = "using Neemle.ApiLite.Declarations;\n"
            + "[assembly: ApiLiteModel(\"orgId\", typeof(" + idType + "), typeof(R.Org), Reach = nameof(R.Org.Reach))]";
        var source = "namespace R { public class Org { public static int Asked; "
            + "public Task<bool> Reach(Guid user, " + idType + " id) { Asked++; return Task.FromResult(true); } }"
            + " [ApiController(\"\")] public class C { [Authorize][Get(\"o/{orgId}\")] "
            + "public Task<IResult> A([CurrentUser] Guid user, " + idType + " orgId) => "
            + "Task.FromResult(Results.Text(\"ok\")); } }";
        var assembly = AuthOpenApiRuntime.Build(source, declarations: declarations);
        var asked = assembly.GetType("R.Org")!.GetField("Asked")!;
        var routeValues = new Dictionary<string, string> { ["orgId"] = value };

        var answer = await AuthOpenApiRuntime.Call(
            assembly, "o/{orgId}", options: new AuthOpenApiRuntime.CallOptions(
                routeValues, Guid1, services => services.AddTransient(assembly.GetType("R.Org")!)));

        Assert.Equal((400, Refused("orgId", kind)), answer);
        Assert.Equal(0, asked.GetValue(null));
    }
}
