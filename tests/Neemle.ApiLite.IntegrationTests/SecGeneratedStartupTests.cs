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

// Rulebook 701.4, auth bypass (fail closed) with the requirements the GENERATOR recorded, not a hand-built list: a
// generated API whose actions need an authenticator, an authorizer, a tenant access and a denial audit does not map
// when the host registered none of them, and the refusal names each service with the action that needs it. The registry
// is process-wide, so the tests run in its collection.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class SecGeneratedStartupTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace SecGenStart;

        [ApiController("things")]
        public sealed class ThingsController
        {
            [Authorize] [Delete("{id}")]
            public Task<IResult> Remove(Guid id) => Task.FromResult(Results.Ok());

            [RequirePermission("things.audit")] [Get("w/{tenantId}/{id}")]
            [AuditPermissionDenial("thing", "read", EntityIdRouteParameter = "id")]
            public Task<IResult> Audit(Guid tenantId, Guid id) => Task.FromResult(Results.Ok());
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() =>
    {
        var name = "SecGenStart" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                name,
                Source.Replace(
                    "namespace SecGenStart;",
                    TenantDeclarations.Access + TenantDeclarations.DenialAudit + "namespace SecGenStart;",
                    StringComparison.Ordinal),
                references, uniqueName: false),
            new ApiGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        Registration = run.Text(RegistrationGenerator.Hint);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    });

    private static string Registration = "";

    private static ApiLiteModule Module()
    {
        var name = Built.Value.GetName().Name;
        var known = ApiLiteRegistry.Modules;
        Assert.True(
            known.Any(m => m.Assembly == name),
            "wanted " + name + ", registered " + string.Join(",", known.Select(m => m.Assembly))
            + " | " + Registration);
        return known.Single(m => m.Assembly == name);
    }

    [Fact(DisplayName = "[SEC][UC-014] the generated module records the authenticator, the authorizer, the tenant "
                        + "access and the denial audit as needed, each with the action that needs it")]
    public void The_generator_records_the_security_services_with_their_actions()
    {
        var needs = Module().Requires.ToDictionary(r => r.Service, r => r.NeededBy);

        Assert.Contains("ThingsController.Remove", needs[typeof(IAuthenticator)], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs[typeof(IAuthenticator)], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs[typeof(IAuthorizer)], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs[typeof(ITenantAccess)], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs[typeof(IPermissionDenialAudit)], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-014] MapApiLite refuses a host that registered none of the services the generated "
                        + "API needs, names each with its action, and maps no route")]
    public void Mapping_without_the_host_services_throws_and_maps_nothing()
    {
        _ = Module();
        var provider = new ServiceCollection().AddLogging().AddRouting().AddApiLite().BuildServiceProvider();
        var builder = new CollectingBuilder(provider);

        var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

        foreach (var service in new[] { typeof(IAuthenticator), typeof(IAuthorizer), typeof(ITenantAccess),
                     typeof(IPermissionDenialAudit) })
            Assert.Contains(service.FullName!, thrown.Message, StringComparison.Ordinal);
        Assert.Contains("ThingsController.Remove", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(builder.DataSources);
    }

    [Fact(DisplayName = "[SEC][UC-014] with the services registered the same generated API maps its routes, so the "
                        + "refusal above is caused by the missing services")]
    public void Mapping_with_the_host_services_maps_the_routes()
    {
        _ = Module();
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite();
        services.AddSingleton<IAuthenticator>(new SecThrowingAuthenticator());
        services.AddSingleton<IAuthorizer>(new StubAuthorizer(false));
        services.AddSingleton<ITenantAccess>(new SecAccess());
        services.AddSingleton<IPermissionDenialAudit>(new SecRecordingAudit());
        var builder = new CollectingBuilder(services.BuildServiceProvider());

        builder.MapApiLite();

        var routes = builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText).ToArray();
        Assert.Contains("/api/v1/things/{id}", routes);
        Assert.Contains("/api/v1/things/w/{tenantId}/{id}", routes);
    }

    private static readonly Type[] Needed =
        [typeof(IAuthenticator), typeof(IAuthorizer), typeof(ITenantAccess), typeof(IPermissionDenialAudit)];

    private static object Instance(Type service) =>
        service == typeof(IAuthenticator) ? new SecThrowingAuthenticator()
        : service == typeof(IAuthorizer) ? new StubAuthorizer(false)
        : service == typeof(ITenantAccess) ? new SecAccess()
        : new SecRecordingAudit();

    public static TheoryData<int> EachService => new() { 0, 1, 2, 3 };

    [Theory(DisplayName = "[SEC][UC-014] with all but one of the four services registered, MapApiLite still refuses "
                          + "and names exactly the one that is missing: no combination of three is enough")]
    [MemberData(nameof(EachService))]
    public void One_missing_service_alone_refuses_the_mapping(int index)
    {
        _ = Module();
        var services = new ServiceCollection().AddLogging().AddRouting().AddApiLite();
        foreach (var present in Needed.Where((_, i) => i != index)) services.AddSingleton(present, Instance(present));
        var builder = new CollectingBuilder(services.BuildServiceProvider());

        var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

        Assert.Contains(Needed[index].FullName!, thrown.Message, StringComparison.Ordinal);
        foreach (var other in Needed.Where((_, i) => i != index))
            Assert.DoesNotContain(other.FullName!, thrown.Message, StringComparison.Ordinal);
        Assert.Empty(builder.DataSources);
    }

    private sealed class CollectingBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}
