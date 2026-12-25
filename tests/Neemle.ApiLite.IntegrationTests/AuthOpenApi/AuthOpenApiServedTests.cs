using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.OpenApiValidity;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class AuthOpenApiServedTests
{
    private const string Source = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace OpenApiServed;

        [ApiController("served")]
        public sealed class ServedController
        {
            [Authorize] [Get("one")] public Task<IResult> One() => Task.FromResult(Results.Ok());
            [Authorize] [Post("two")] public Task<IResult> Two() => Task.FromResult(Results.Ok());
            [Authorize] [Delete("three")] public Task<IResult> Three() => Task.FromResult(Results.Ok());
            [Get("open")] public Task<IResult> Open() => Task.FromResult(Results.Ok());
        }
        """;

    private static readonly (string Verb, string Path)[] Protected =
        [("get", "/api/v1/served/one"), ("post", "/api/v1/served/two"), ("delete", "/api/v1/served/three")];

    private static readonly Lazy<ApiLiteModule> Built = new(() =>
    {
        var name = "OpenApiServed" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return ApiLiteRegistry.Modules.Single(m => m.Assembly == name);
    });

    private sealed class DemoShapedAuthenticator : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) =>
            ctx.Request.Headers.Authorization.ToString() == "Bearer demo-token"
                ? "7d1f4c2a-0b9e-4e55-9a51-3c2f6b8d1e01"
                : null;
    }

    private static void MapIsolated(ApiLiteModule module, WebApplication app)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            modules.Add(module);
            try { app.MapApiLite(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    private static async Task<(OpenApiValidation Validation, JsonElement Schemes)> Get(
        Action<ApiLiteOptions> configure, IAuthenticator? authenticator = null)
    {
        var module = Built.Value;
        await using var host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddApiLite(configure);
                if (authenticator is not null) services.AddSingleton(authenticator);
            },
            app => MapIsolated(module, app));
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

        using var response = await client.GetAsync("/openapi.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var document = await response.Content.ReadAsStringAsync();
        using var parsed = JsonDocument.Parse(document);
        var schemes = parsed.RootElement.GetProperty("components").GetProperty("securitySchemes").Clone();
        return (OpenApiValidator.Validate(document), schemes);
    }

    private static void ValidAndProtectedBy(OpenApiValidation validation, params string[] names)
    {
        Assert.Empty(validation.Errors);
        foreach (var (verb, path) in Protected)
            Assert.Equal(names, validation.SecurityOf(verb, path).Select(r => Assert.Single(r.Schemes).Key));
        Assert.Empty(validation.SecurityOf("get", "/api/v1/served/open"));
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC1] over real HTTP a host with a demo-shaped authenticator serves a "
                        + "valid document declaring bearer")]
    public async Task The_demo_shaped_host_serves_a_valid_document()
    {
        var (validation, schemes) = await Get(_ => { }, new DemoShapedAuthenticator());

        Assert.Equal("""{"bearer":{"type":"http","scheme":"bearer"}}""", schemes.GetRawText());
        ValidAndProtectedBy(validation, "bearer");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC2] over real HTTP a PAT-only host declares pat and no bearer")]
    public async Task A_pat_host_serves_pat_only()
    {
        var pat = new AuthOpenApiServedProvider("pat", OpenApiSecuritySchemeObject.Http("bearer"));

        var (validation, schemes) = await Get(o => o.Auth.Rest.Use(pat));

        Assert.Equal("""{"pat":{"type":"http","scheme":"bearer"}}""", schemes.GetRawText());
        ValidAndProtectedBy(validation, "pat");
    }

    [Fact(DisplayName = "[UC-030] [APIL-133 AC6] over real HTTP an apiKey host names its scheme on every protected "
                        + "operation, never bearer")]
    public async Task An_api_key_host_serves_its_scheme()
    {
        var key = new AuthOpenApiServedProvider(
            "key", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"));

        var (validation, schemes) = await Get(o => o.Auth.Rest.Use(key));

        Assert.Equal("""{"key":{"type":"apiKey","name":"X-Key","in":"header"}}""", schemes.GetRawText());
        ValidAndProtectedBy(validation, "key");
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 AC6] over real HTTP three providers are three alternatives, and an MCP "
                        + "provider is absent")]
    public async Task Three_providers_are_served_as_alternatives()
    {
        var key = new AuthOpenApiServedProvider(
            "key", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key"));
        var oidc = new AuthOpenApiServedProvider(
            "oidc", OpenApiSecuritySchemeObject.OpenIdConnect("http://keycloak:8080/openid-configuration"));
        var pat = new AuthOpenApiServedProvider("pat", OpenApiSecuritySchemeObject.Http("bearer"));
        var mcp = new AuthOpenApiServedProvider("mcp", OpenApiSecuritySchemeObject.Http("bearer"));

        var (validation, schemes) = await Get(o =>
        {
            o.Auth.Rest.Use(key).Use(oidc).Use(pat);
            o.Auth.Mcp.Use(mcp);
        });

        Assert.Equal(["key", "oidc", "pat"], schemes.EnumerateObject().Select(s => s.Name));
        ValidAndProtectedBy(validation, "key", "oidc", "pat");
    }
}
