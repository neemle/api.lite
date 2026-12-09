using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class ProviderHarness
{
    internal sealed class Registered(params Type[] services) : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => services.Contains(serviceType);

        public bool IsKeyedService(Type serviceType, object? serviceKey) => false;
    }

    internal sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();
    }

    internal static ApiLiteModule Module(string assembly, params ApiLiteRequirement[] needs) =>
        new(assembly, _ => { }, "\"/p\":{}", "\"S\":{}", needs);

    internal static ApiLiteRequirement Protected(string sites) => new(typeof(IAuthenticator), sites);

    internal static ApiLiteMcpHostRegistration Host(string assembly, params ApiLiteRequirement[] needs) =>
        new(assembly, "Host", _ => throw new NotSupportedException(), needs);

    internal static Routes Build(Action<ApiLiteOptions> options, params Type[] registered)
    {
        var services = new ServiceCollection().AddLogging().AddApiLite(options);
        foreach (var service in registered) services.AddSingleton(service, _ => throw new NotSupportedException());
        return new Routes(services.BuildServiceProvider());
    }

    internal static void Isolated(Action action)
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
}
