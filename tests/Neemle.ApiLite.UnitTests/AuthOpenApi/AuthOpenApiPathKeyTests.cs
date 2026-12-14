using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiPathKeyTests
{
    private static (Assembly Assembly, string Document) Generate(string prefix, params (string, string)[] actions)
    {
        var methods = actions.Select((a, i) => "[Neemle.ApiLite." + a.Item1 + "(@\"" + a.Item2
            + "\")] public Task<IResult> A" + i + "() => Task.FromResult(Results.Ok());");
        var source = "using System.Threading.Tasks; using Microsoft.AspNetCore.Http; namespace PathKeys; "
            + "[Neemle.ApiLite.ApiController(\"" + prefix + "\")] public class C { " + string.Join(" ", methods) + " }";
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("PathKeys", source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator());
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        return (assembly, SecOpenApi.Document(assembly));
    }

    private static string[] Served(Assembly assembly)
    {
        var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        return [.. EndpointRuntimeHarness.Endpoints(assembly, services).Select(e => e.RoutePattern.RawText!)];
    }

    private static (string Key, string Methods)[] Paths(string document)
    {
        using var parsed = JsonDocument.Parse(document);
        return
        [
            .. parsed.RootElement.GetProperty("paths").EnumerateObject()
                .Select(p => (p.Name, string.Join(",", p.Value.EnumerateObject().Select(o => o.Name)))),
        ];
    }

    private static string Declared(string document, string key)
    {
        using var parsed = JsonDocument.Parse(document);
        var operation = parsed.RootElement.GetProperty("paths").GetProperty(key).GetProperty("get");
        return operation.TryGetProperty("parameters", out var parameters)
            ? string.Join(",", parameters.EnumerateArray().Select(p => p.GetProperty("name").GetString()))
            : "";
    }

    private static string Expressions(string key) => string.Join(
        ",",
        Regex.Matches(key.Replace("{{", "").Replace("}}", ""), @"\{([^}]*)\}").Select(m => m.Groups[1].Value));

    private static string AsTheRouterReads(string route) => "/" + string.Join(
        "/", RoutePatternFactory.Parse(route).PathSegments.Select(s => string.Concat(s.Parts.Select(Written))));

    private static string Written(RoutePatternPart part) => part switch
    {
        RoutePatternParameterPart parameter => "{" + parameter.Name + "}",
        RoutePatternSeparatorPart separator => separator.Content,
        _ => ((RoutePatternLiteralPart)part).Content.Replace("{", "{{").Replace("}", "}}"),
    };

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a route is documented under a path template that starts with a "
                          + "slash and names its parameters, and the route served is the one written")]
    [InlineData("", "items", "/items", "")]
    [InlineData("", "/items", "/items", "")]
    [InlineData("", "~/items", "/items", "")]
    [InlineData("", "", "/", "")]
    [InlineData("", "items/{id:guid}", "/items/{id}", "id")]
    [InlineData("", "items/{id?}", "/items/{id}", "id")]
    [InlineData("", "items/{page=1}", "/items/{page}", "page")]
    [InlineData("", "files/{*rest}", "/files/{rest}", "rest")]
    [InlineData("", "files/{**rest}", "/files/{rest}", "rest")]
    [InlineData("", "codes/{code:regex(^[0-9]{{3}}$)}", "/codes/{code}", "code")]
    [InlineData("", "files/{name}.{ext?}", "/files/{name}.{ext}", "name,ext")]
    [InlineData("", "a/{{b}}/{c:int}", "/a/{{b}}/{c}", "c")]
    [InlineData("", "x-ray/{id:int:min(1)}", "/x-ray/{id}", "id")]
    [InlineData("things", "{id:guid}", "/api/v1/things/{id}", "id")]
    public void A_route_is_documented_as_a_template(string prefix, string route, string key, string names)
    {
        var (assembly, document) = Generate(prefix, ("Get", route));

        var served = Assert.Single(Served(assembly));
        Assert.Equal(prefix.Length == 0 ? route : "/api/v1/" + prefix + "/" + route, served);
        Assert.Equal(key, Assert.Single(Paths(document)).Key);
        Assert.Equal(AsTheRouterReads(served), key);
        Assert.Equal(names, Declared(document, key));
        Assert.Equal(names, Expressions(key));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] a brace the router would refuse is written as it stands")]
    [InlineData("items/{id", "/items/{id")]
    [InlineData("items/{}", "/items/{}")]
    [InlineData("items/{?}/a", "/items/{?}/a")]
    public void A_refused_template_is_not_rewritten(string route, string key) =>
        Assert.Equal(key, Assert.Single(Paths(Generate("", ("Get", route)).Document)).Key);

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] routes that read as one path share one path item")]
    public void One_path_has_one_item()
    {
        var (_, document) = Generate(
            "",
            ("Get", "items"), ("Post", "/items"), ("Delete", "items/{id:guid}"), ("Get", "items/{id:int}"));

        Assert.Equal([("/items", "get,post"), ("/items/{id}", "delete,get")], Paths(document));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] routes that would put two operations of one method under one path "
                        + "are numbered, so no operation is lost")]
    public void A_collision_keeps_the_written_keys()
    {
        var (_, document) = Generate(
            "",
            ("Get", "items/{id:int}"), ("Get", "items/{id:alpha}"), ("Delete", "items/{id:alpha}"),
            ("Get", "other/{x?}"));

        Assert.Equal([("/items/{id}", "get"), ("/items/{id}#2", "get,delete"), ("/other/{x}", "get")], Paths(document));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 AC1] the operations of one written route join the first item of their "
                          + "path that lacks their methods, and a number skips a key a route writes")]
    [InlineData(
        "Get:items/{id:int} Get:items/{id:alpha} Delete:items/{id:guid}",
        "/items/{id}=get,delete /items/{id}#2=get")]
    [InlineData("Get:items Get:items", "/items=get /items#2=get")]
    [InlineData("Get:a#2 Get:a Get:/a", "/a#2=get /a=get /a#3=get")]
    [InlineData("Get:items/{} Delete:items/{id}", "/items/{}=get,delete")]
    public void Items_take_the_first_free_place(string actions, string expected)
    {
        var (_, document) = Generate(
            "", [.. actions.Split(' ').Select(a => a.Split(':', 2)).Select(a => (a[0], a[1]))]);

        Assert.Equal(expected, string.Join(" ", Paths(document).Select(p => p.Key + "=" + p.Methods)));
    }
}
