using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Neemle.ApiLite.Tests;

internal static class StartedServices
{
    internal static async Task CycleAsync(IServiceProvider services)
    {
        var hosted = services.GetServices<IHostedService>().OfType<IHostedLifecycleService>().ToList();
        foreach (var one in hosted)
        {
            await one.StartingAsync(default);
            await one.StartAsync(default);
            await one.StartedAsync(default);
            await one.StoppingAsync(default);
            await one.StopAsync(default);
            await one.StoppedAsync(default);
        }
    }
}
