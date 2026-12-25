using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DemoServedDocumentTests
{
    private const string Item = "/api/v1/items/{id}";

    private const string Caller = "/api/v1/caller";

    private const string Bearer = """{"type":"http","scheme":"bearer"}""";

    private const string Pat = """{"type":"http","scheme":"bearer","bearerFormat":"PAT"}""";

    // demo/Caller.cs is not among DemoBuild's files, whose goldens are of the other three: it is compiled beside them, with
    // stand-ins for the two types of the demo it names, so that the served document holds every route the demo serves.
    private static readonly Lazy<LiveModule> CallerModule = new(() => LiveModule.Compile(
        "DemoCaller",
        "global using System;\nglobal using System.Threading.Tasks;\n" + DemoBuild.Source("demo/Caller.cs")
        + "\npublic sealed record DemoPat(string Id);\n[McpToolHost] public partial class CallerMcp : McpHost;\n"));

    [Fact(DisplayName = "[UC-030] [APIL-160 AC3] the /openapi.json the demo serves is valid, declares bearer and "
        + "requires it of the protected operation only")]
    public async Task The_demo_host_document()
    {
        var (validation, document) = await Served(services =>
        {
            services.AddApiLite();
            services.AddSingleton(typeof(IAuthenticator), DemoType("DemoAuthenticator"));
        });

        Assert.Empty(validation.Findings);
        Declares(document, ("bearer", Bearer));
        Assert.Equal(["bearer:0"], Alternatives(validation));
        ServesEveryGeneratedRoute(document);
        ProtectsOnlyTheDelete(validation, document);
    }

    [Fact(DisplayName = "[UC-030] [APIL-160 AC3] the /openapi.json of the demo's two-provider host is valid, declares "
        + "the REST providers and offers them as alternatives in list order")]
    public async Task The_demo_providers_host_document()
    {
        var (validation, document) = await Served(services =>
            DemoType("DemoProviders").GetMethod("Configure")!.Invoke(null, [services]));

        Assert.Empty(validation.Findings);
        Declares(document, ("bearer", Bearer), ("pat", Pat));
        Assert.Equal(["pat:0", "bearer:0"], Alternatives(validation));
        ServesEveryGeneratedRoute(document);
        ProtectsOnlyTheDelete(validation, document);
    }

    private static Type DemoType(string name) => DemoBuild.Demo.Assembly.GetType("ApiLiteDemo." + name, true)!;

    private static async Task<(OpenApiValidation Validation, JsonElement Document)> Served(
        Action<IServiceCollection> authentication)
    {
        var built = DemoBuild.Demo;
        var module = ApiLiteRegistry.Modules.Single(m => m.Assembly == "ApiLiteDemo");
        var caller = CallerModule.Value.Module;
        await using var host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddSingleton(DemoType("ItemStore"));
                services.AddSingleton(DemoType("FieldRegistry"));
                authentication(services);
            },
            app => RegistryAlone.Run((modules, hosts) =>
            {
                modules.Add(module);
                modules.Add(caller);
                hosts.Add(built.Registration);
                return app.MapApiLite();
            }));
        using var client = host.Client();
        using var response = await client.GetAsync(new ApiLiteOptions().OpenApiPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        Assert.True(document.RootElement.GetProperty("paths").TryGetProperty(Caller, out _), text);
        return (OpenApiValidator.Validate(text), document.RootElement.Clone());
    }

    private static void Declares(JsonElement document, params (string Name, string Json)[] expected)
    {
        var declared = document.GetProperty("components").GetProperty("securitySchemes");

        Assert.Equal(
            expected.Select(e => e.Name), declared.EnumerateObject().Select(s => s.Name).Order(StringComparer.Ordinal));
        foreach (var (name, json) in expected)
        {
            using var wanted = JsonDocument.Parse(json);
            Assert.True(
                JsonElement.DeepEquals(wanted.RootElement, declared.GetProperty(name)),
                declared.GetProperty(name).GetRawText());
        }
    }

    private static string[] Alternatives(OpenApiValidation validation) =>
    [
        .. validation.SecurityOf("delete", Item)
            .Select(r => string.Join("+", r.Schemes.Select(s => s.Key + ":" + s.Value.Count))),
    ];

    private static IEnumerable<(string Method, string Path)> Operations(JsonElement document) =>
        document.GetProperty("paths").EnumerateObject()
            .SelectMany(path => path.Value.EnumerateObject()
                .Where(member => member.Value.ValueKind == JsonValueKind.Object)
                .Select(member => (member.Name, path.Name)));

    // The routes a controller of the demo serves are the "generated" rows of the route list of stage 3.
    private static void ServesEveryGeneratedRoute(JsonElement document)
    {
        var listed = DemoBuild.Source("docker/test/curl/routes.txt").Split('\n')
            .Where(line => !line.StartsWith('#'))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(row => row.Length > 3 && row[3] == "generated")
            .Select(row => row[1].ToLowerInvariant() + " " + row[2])
            .Order(StringComparer.Ordinal)
            .ToArray();
        var served = Operations(document).Select(o => o.Method + " " + o.Path).Order(StringComparer.Ordinal).ToArray();

        Assert.NotEmpty(listed);
        Assert.Equal(listed, served);
    }

    // Effective requirements: an operation's own security, or the document's when it states none.
    private static void ProtectsOnlyTheDelete(OpenApiValidation validation, JsonElement document)
    {
        Assert.False(document.TryGetProperty("security", out _), document.GetRawText());
        var secured = Operations(document)
            .Where(o => validation.SecurityOf(o.Method, o.Path).Count > 0)
            .Select(o => o.Method + " " + o.Path)
            .ToArray();

        Assert.Equal(["delete " + Item], secured);
    }
}
