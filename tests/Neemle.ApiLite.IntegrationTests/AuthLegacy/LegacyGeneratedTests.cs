using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-156 (A1c) AC7: the legacy wrapper through a Roslyn-compiled generated module and the real MapApiLite, with a host
// authenticator shaped like the demo's DemoAuthenticator (one fixed bearer token mapped to one user).
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class LegacyGeneratedTests
{
    private const string One = "/api/v1/legacy/one";
    private const string Open = "/api/v1/legacy/open";
    private const string Token = "demo-token";

    private const string Source = """
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace LegacyGen;

        public static class Marker
        {
            public static int Calls;
        }

        [ApiController("legacy")]
        public sealed class LegacyController
        {
            [Authorize] [Get("one")]
            public Task<IResult> One()
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text("ran:one", "text/plain"));
            }

            [Get("open")]
            public Task<IResult> Open() => Task.FromResult(Results.Text("ran:open", "text/plain"));
        }
        """;

    private static readonly Lazy<(ApiLiteModule Module, Assembly Assembly)> Built = new(() =>
    {
        var name = "LegacyGen" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return (ApiLiteRegistry.Modules.Single(m => m.Assembly == name), assembly);
    });

    private static int Ran() => (int)Built.Value.Assembly.GetType("LegacyGen.Marker")!.GetField("Calls")!.GetValue(null)!;

    private sealed class Builder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);

        internal RouteEndpoint[] Endpoints() => [.. DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];
    }

    private sealed class DemoShapedAuthenticator : IAuthenticator
    {
        private int asked;

        internal int Asked => Volatile.Read(ref asked);

        public string? Authenticate(HttpContext ctx)
        {
            Interlocked.Increment(ref asked);
            return ctx.Request.Headers.Authorization.ToString() == "Bearer " + Token ? "7d1f4c2a-0b9e-4e55-9a51-3c2f6b8d1e01" : null;
        }
    }

    private static Builder Host(Action<ApiLiteOptions> options, IAuthenticator own, bool first)
    {
        var module = Built.Value.Module;
        Builder? builder = null;
        Isolated(module, () =>
        {
            var services = new ServiceCollection().AddLogging().AddRouting();
            if (first) services.AddSingleton(own);
            services.AddApiLite(options);
            if (!first) services.AddSingleton(own);
            builder = new Builder(services.BuildServiceProvider());
            builder.MapApiLite();
        });
        return builder!;
    }

    private static void Isolated(ApiLiteModule module, Action action)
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
            try { action(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    private static async Task<(int Status, string Body, string? Challenge)> Send(Builder builder, string route, string? token = null)
    {
        Built.Value.Assembly.GetType("LegacyGen.Marker")!.GetField("Calls")!.SetValue(null, 0);
        var endpoint = builder.Endpoints().Single(e => e.RoutePattern.RawText == route);
        var context = new DefaultHttpContext { RequestServices = builder.ServiceProvider };
        context.Request.Method = "GET";
        context.Response.Body = new MemoryStream();
        if (token is not null) context.Request.Headers.Authorization = "Bearer " + token;
        await Task.Run(() => endpoint.RequestDelegate!(context));
        return (context.Response.StatusCode, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()),
            context.Response.Headers.WWWAuthenticate.Count == 0 ? null : context.Response.Headers.WWWAuthenticate.ToString());
    }

    [Theory(DisplayName = "[SEC][UC-034] [APIL-156 AC1] a generated protected action behind a demo-shaped host authenticator: the token is served, a missing or wrong one is the unchanged 401 with no challenge, in either registration order")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_legacy_host_serves_and_refuses_as_before(bool first)
    {
        var own = new DemoShapedAuthenticator();
        var host = Host(_ => { }, own, first);

        var served = await Send(host, One, Token);
        Assert.Equal((200, "ran:one", (string?)null), served);
        Assert.Equal(1, Ran());

        foreach (var token in new string?[] { null, "wrong" })
        {
            var refused = await Send(host, One, token);
            Assert.Equal((401, "{\"error\":\"Unauthorized\"}", (string?)null), refused);
            Assert.Equal(0, Ran());
        }

        Assert.Equal(3, own.Asked);
    }

    [Fact(DisplayName = "[UC-034] [APIL-156 AC1] a generated public action never asks the legacy authenticator")]
    public async Task A_public_action_asks_no_one()
    {
        var own = new DemoShapedAuthenticator();
        var host = Host(_ => { }, own, false);

        var reply = await Send(host, Open);

        Assert.Equal(200, reply.Status);
        Assert.Equal(0, own.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-034] [APIL-156 AC1] the registry of a generated legacy host shows the provider bearer on both surfaces")]
    public void The_registry_shows_the_legacy_provider()
    {
        var host = Host(_ => { }, new DemoShapedAuthenticator(), false);
        var auth = host.ServiceProvider.GetRequiredService<ApiLiteOptions>().Auth;

        Assert.Equal("bearer", Assert.Single(auth.Rest.Entries).Provider.Name);
        Assert.Equal("bearer", Assert.Single(auth.Mcp.Entries).Provider.Name);
    }

    [Theory(DisplayName = "[SEC][UC-029] [APIL-156 AC2] a generated action behind a configured surface authenticates with its providers, never the host authenticator, and Auth.Rest.UseRegisteredAuthenticator() brings the host's back")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_configured_surface_does_not_ask_the_host(bool explicitly)
    {
        var own = new DemoShapedAuthenticator();
        var provider = new FakeAuthenticationProvider("p", FakeAuthStep.Authenticated(new AuthPrincipal("provider-user", "fake", CredentialKind.Bearer)));
        var host = Host(o =>
        {
            if (explicitly) o.Auth.Rest.UseRegisteredAuthenticator();
            else o.Auth.Rest.Use(provider);
        }, own, false);

        var reply = await Send(host, One, Token);

        Assert.Equal(200, reply.Status);
        Assert.Equal(explicitly ? 1 : 0, own.Asked);
        Assert.Equal(explicitly ? 0 : 1, provider.Calls);
    }
}
