using System.Reflection;
using System.Text.Json;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.AuthOpenApiFixtures;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class AuthOpenApiGeneratedRouteTests
{
    private const string Controller = """
        using System.Threading.Tasks;

        [Neemle.ApiLite.ApiController]
        public class ThingsController
        {
            [Neemle.ApiLite.Get("x-ray")] [Neemle.ApiLite.Authorize]
            public Task<string> Scan() => Task.FromResult("");

            [Neemle.ApiLite.Post("x-events")] [Neemle.ApiLite.Authorize]
            public Task<string> Push() => Task.FromResult("");

            [Neemle.ApiLite.Get("/list")] [Neemle.ApiLite.Authorize]
            public Task<string> List() => Task.FromResult("");
        }
        """;

    private static string Generated()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AuthOpenApiRoutes", Controller, GeneratorCompileHarness.ShippedReferences());
        var outcome = GeneratorCompileHarness.Run(compilation, new OpenApiGenerator());
        var type = GeneratorCompileHarness.EmitAndLoad(outcome).GetTypes()
            .Single(t => t.Name.EndsWith("OpenApi", StringComparison.Ordinal));
        return (string)type.GetField("Paths", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!;
    }

    private static string[] Securities(string document)
    {
        using var parsed = JsonDocument.Parse(document);
        return
        [
            .. parsed.RootElement.GetProperty("paths").EnumerateObject().SelectMany(p => p.Value.EnumerateObject()
                .Select(o => o.Name + " " + p.Name + " " + o.Value.GetProperty("security").GetRawText())),
        ];
    }

    [Theory(DisplayName = "[SEC][UC-030] [APIL-131 AC2] every generated operation names the REST provider, whatever "
                          + "its route text")]
    [InlineData("pat")]
    [InlineData("key")]
    [InlineData("oauth")]
    public void Generated_routes_follow_the_provider(string name) => Isolated(() =>
    {
        var provider = name switch { "pat" => Bearer(name), "key" => Key(name), _ => Code(name) };
        ApiLiteRegistry.Register(Paths(Generated()));
        var routes = Build(o => o.Auth.Rest.Use(provider));

        routes.MapApiLite();

        var document = Served(routes).GetAwaiter().GetResult();
        var security = "[{\"" + name + "\":[]}]";
        Assert.Equal(
            ["get /x-ray " + security, "post /x-events " + security, "get /list " + security], Securities(document));
        Assert.Empty(OpenApiValidator.Validate(document).Findings);
    });

    [Fact(DisplayName = "[SEC][UC-030] [APIL-131 AC4] the start-up check reads every generated operation, whatever "
                        + "its route text")]
    public void Generated_routes_are_checked() => Isolated(() =>
    {
        ApiLiteRegistry.Register(Paths(Generated()));
        var routes = Build(_ => { });

        var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

        Assert.Equal(
            "Neemle.ApiLite: the OpenAPI document names security schemes that no REST provider declares:\n"
            + "- get /x-ray names the security scheme '@apilite.rest'\n"
            + "- post /x-events names the security scheme '@apilite.rest'\n"
            + "- get /list names the security scheme '@apilite.rest'",
            thrown.Message);
        Assert.Empty(routes.DataSources);
    });
}
