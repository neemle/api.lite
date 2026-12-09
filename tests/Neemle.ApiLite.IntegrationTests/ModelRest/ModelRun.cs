using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

internal sealed class ModelRun(Assembly assembly)
{
    internal static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private readonly Dictionary<string, object> instances = [];

    internal object Of(string type)
    {
        var instance = Activator.CreateInstance(assembly.GetType(type)!)!;
        instances[type] = instance;
        return instance;
    }

    internal List<string> Calls(string type = "LvAccess") => Rows(instances[type], "Calls");

    internal static List<string> Rows(object target, string property = "Rows") =>
        (List<string>)target.GetType().GetProperty(property)!.GetValue(target)!;

    internal static void Set(object target, string property, object? value) =>
        target.GetType().GetProperty(property)!.SetValue(target, value);

    internal async Task<Captured> Send(string route, string[]? values = null, Action<IServiceCollection>? more = null)
    {
        var services = BaseServices(Uid.ToString());
        foreach (var (type, instance) in instances) services.AddSingleton(assembly.GetType(type)!, instance);
        more?.Invoke(services);
        var provider = services.BuildServiceProvider();
        var endpoint = Endpoints(assembly, provider).Single(e => e.RoutePattern.RawText == route);
        var routeValues = new Dictionary<string, string>();
        for (var i = 0; values is not null && i + 1 < values.Length; i += 2) routeValues[values[i]] = values[i + 1];
        return await InvokeAsync(endpoint, provider, routeValues);
    }
}
