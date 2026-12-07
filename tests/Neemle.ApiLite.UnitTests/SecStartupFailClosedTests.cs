using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, auth bypass (fail closed) and memory (accumulation): the library ships no authenticator, authorizer,
// tenant access or denial audit, so a host that forgot one must not start; and the process-wide registry must not
// grow when the same generated assembly registers again. The registry is shared by the whole process, so these tests
// use their own assembly name and judge only the entries that carry it, never a global count.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class SecStartupFailClosedTests
{
    private static readonly ApiLiteRequirement[] Needs =
    [
        new(typeof(IAuthenticator), "Items.Remove"),
        new(typeof(ITenantAccess), "Items.List"),
        new(typeof(IAuthorizer), "Items.Update"),
        new(typeof(IPermissionDenialAudit), "Items.Update"),
    ];

    private static ApiLiteModule Module(string marker = "") =>
        new("SecProbe.Startup", _ => { }, marker, "", Needs);

    [Fact(DisplayName = "[SEC][UC-014] with no host service registered, start-up lists EVERY service the generated API "
                        + "needs and the action that needs it: nothing is defaulted to open")]
    public void Every_unregistered_service_is_listed_with_its_action()
    {
        var missing = ApiLiteExtensions.Missing(new Registered(), [Module()]);

        Assert.Equal(Needs.Length, missing.Count);
        foreach (var need in Needs)
            Assert.Contains(missing, line => line.Contains(need.Service.FullName!, StringComparison.Ordinal)
                && line.Contains("SecProbe.Startup: " + need.NeededBy, StringComparison.Ordinal));
    }

    public static TheoryData<int> EachService => new() { 0, 1, 2, 3 };

    [Theory(DisplayName = "[SEC][UC-014] with all but one service registered, start-up still refuses and names exactly "
                          + "the one that is missing (authenticator, tenant access, authorizer, denial audit)")]
    [MemberData(nameof(EachService))]
    public void One_missing_service_alone_is_enough_to_refuse(int index)
    {
        var present = Needs.Where((_, i) => i != index).Select(n => n.Service).ToArray();

        var missing = ApiLiteExtensions.Missing(new Registered(present), [Module()]);

        var line = Assert.Single(missing);
        Assert.Contains(Needs[index].Service.FullName!, line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-014] with every service registered, nothing is reported, so the refusals above are "
                        + "caused by the missing services alone")]
    public void Registered_services_are_not_reported()
    {
        var missing = ApiLiteExtensions.Missing(new Registered([.. Needs.Select(n => n.Service)]), [Module()]);

        Assert.Empty(missing);
    }

    [Fact(DisplayName = "[SEC][UC-014] mapping the API without AddApiLite() throws before any route is mapped")]
    public void Mapping_without_the_options_throws()
    {
        var builder = new EmptyBuilder(new ServiceCollection().BuildServiceProvider());

        var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

        Assert.Contains("AddApiLite", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(builder.DataSources);
    }

    [Fact(DisplayName = "[SEC][UC-014] a generated assembly that registers again REPLACES its entry instead of adding "
                        + "one: the registry does not grow with repeated registration")]
    public void Registering_the_same_assembly_again_does_not_accumulate()
    {
        for (var i = 0; i < 500; i++) ApiLiteRegistry.Register(Module("round-" + i));

        var mine = ApiLiteRegistry.Modules.Where(m => m.Assembly == "SecProbe.Startup").ToArray();

        var kept = Assert.Single(mine);
        Assert.Equal("round-499", kept.OpenApiPaths);
    }

    private sealed class Registered(params Type[] services) : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => services.Contains(serviceType);
    }

    private sealed class EmptyBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}
