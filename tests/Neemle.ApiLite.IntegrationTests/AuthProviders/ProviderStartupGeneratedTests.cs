using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class ProviderStartupGeneratedTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace ProviderStartGen;

        [ApiController("things")]
        public sealed class ThingsController
        {
            [Authorize] [Get("one")] public Task<IResult> One() => Task.FromResult(Results.Ok());
            [Authorize] [Get("two")] public Task<IResult> Two() => Task.FromResult(Results.Ok());
            [Authorize] [Get("three")] public Task<IResult> Three() => Task.FromResult(Results.Ok());
            [Authorize] [Get("four")] public Task<IResult> Four() => Task.FromResult(Results.Ok());
            [Authorize] [Get("five")] public Task<IResult> Five() => Task.FromResult(Results.Ok());
            [Get("open")] public Task<IResult> Open() => Task.FromResult(Results.Ok());
        }
        """;

    private static readonly Lazy<ApiLiteModule> Built = new(() =>
    {
        var name = "ProviderStartGen" + Guid.NewGuid().ToString("N");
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

    private static void Isolated(Action action)
    {
        var module = Built.Value;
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

    private static CollectingBuilder Host(Action<ApiLiteOptions> options, bool authenticator = false)
    {
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite(options);
        if (authenticator) services.AddSingleton<IAuthenticator>(new SecThrowingAuthenticator());
        return new CollectingBuilder(services.BuildServiceProvider());
    }

    private static string[] Routes(CollectingBuilder builder) =>
        [.. builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText!)];

    [Fact(DisplayName = "[SEC][UC-029] the generator records the five protected actions of a controller as the need of the authenticator, three named")]
    public void The_generator_records_the_protected_actions()
    {
        var needed = Built.Value.Requires.Single(r => r.Service == typeof(IAuthenticator)).NeededBy;

        Assert.Equal("ThingsController.One, ThingsController.Two, ThingsController.Three and 2 more", needed);
    }

    [Fact(DisplayName = "[SEC][UC-029] a started host whose REST surface is set to None() refuses with the fixed text built from the generated requirement, and maps no route")]
    public void None_refuses_the_generated_host()
    {
        Isolated(() =>
        {
            var builder = Host(o => o.Auth.Rest.None(), authenticator: true);

            var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

            Assert.Contains(
                "- Auth.Rest has no provider but 5 protected actions need a caller: "
                + "ThingsController.One, ThingsController.Two, ThingsController.Three and 2 more.",
                thrown.Message, StringComparison.Ordinal);
            Assert.Empty(builder.DataSources);
        });
    }

    [Fact(DisplayName = "[SEC][UC-029] a started host with neither an IAuthenticator nor a provider refuses naming IAuthenticator and the REST list, and maps no route")]
    public void Neither_refuses_the_generated_host()
    {
        Isolated(() =>
        {
            var builder = Host(_ => { });

            var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

            Assert.Contains("Neemle.ApiLite.IAuthenticator, needed by", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("options.Auth.Rest.Use(provider)", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(builder.DataSources);
        });
    }

    [Fact(DisplayName = "[UC-029] a started host with one provider on the REST surface and no IAuthenticator maps its routes")]
    public void A_provider_starts_the_generated_host()
    {
        Isolated(() =>
        {
            var builder = Host(o => o.Auth.Rest.Use(new StubProvider("bearer")));

            builder.MapApiLite();

            Assert.Contains("/api/v1/things/one", Routes(builder));
            Assert.Contains("/api/v1/things/open", Routes(builder));
        });
    }

    [Fact(DisplayName = "[UC-034] a started host with an IAuthenticator and no provider configured maps its routes as before")]
    public void The_authenticator_alone_starts_the_generated_host()
    {
        Isolated(() =>
        {
            var builder = Host(_ => { }, authenticator: true);

            builder.MapApiLite();

            Assert.Contains("/api/v1/things/five", Routes(builder));
        });
    }

    private sealed class StubProvider(string name) : IAuthenticationProvider
    {
        public string Name { get; } = name;

        public AuthSchemeDescriptor Descriptor { get; } = new("stub", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(AuthResult.Anonymous());
    }

    private sealed class CollectingBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}
