using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class SubscribeRig : IDisposable
{
    internal const string Declared = "\"capabilities\":{\"tools\":{\"listChanged\":true}}";

    internal const string NotDeclared = "\"capabilities\":{\"tools\":{}}";

    private readonly ServiceProvider services;

    internal SubscribeRig(IMcpChangeSignal signal)
    {
        services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(signal)
            .AddApiLite(options =>
            {
                options.Mcp.Eras = McpEras.Both;
                options.Mcp.TimeProvider = Time;
            })
            .BuildServiceProvider();
        services.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
    }

    internal ManualTimeProvider Time { get; } = new();

    internal IServiceProvider Services => services;

    internal async Task<string> DiscoverAsync()
    {
        var context = new DefaultHttpContext { RequestServices = services };
        using var response = new MemoryStream();
        context.Response.Body = response;
        using var request = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"server/discover"}""");
        var call = new McpModernCall(context, "server/discover", "1", request.RootElement, new McpCaller(null));
        await (await McpServerDiscover.HandleAsync(call)).ExecuteAsync(context);
        return Encoding.UTF8.GetString(response.ToArray());
    }

    internal async Task<McpListenCall> ListenAsync()
    {
        var sink = new McpListenSink();
        var lifetime = new McpListenLifetime();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Features.Set<IHttpRequestLifetimeFeature>(lifetime);
        context.Response.Body = sink;
        context.Request.Headers.Accept = "text/event-stream";
        using var request = JsonDocument.Parse($$"""{"jsonrpc":"2.0","id":1,"params":{{McpListenRig.ToolsFilter}}}""");
        var call = new McpModernCall(
            context, McpSubscriptionsListen.Method, "1", request.RootElement, new McpCaller(null));
        var result = await McpSubscriptionsListen.HandleAsync(call);
        return new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context));
    }

    internal McpListenRegistry Registry => services.GetRequiredService<McpListenRegistry>();

    internal IMcpToolRegistry Tools => services.GetRequiredService<IMcpToolRegistry>();

    internal Task<McpListenCall> ListenApart() =>
        Task.Factory.StartNew(ListenAsync, TaskCreationOptions.LongRunning).Unwrap();

    internal Task<string> DiscoverApart() =>
        Task.Factory.StartNew(DiscoverAsync, TaskCreationOptions.LongRunning).Unwrap();

    internal async Task<T> AdvanceUntilAnsweredAsync<T>(Task<T> pending)
    {
        using var detector = new CancellationTokenSource(DistributionInstance.Detector);
        while (!pending.IsCompleted)
        {
            Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(1, detector.Token);
        }

        return await pending;
    }

    internal async Task<string> DiscoverUntilAsync(string expected)
    {
        using var detector = new CancellationTokenSource(DistributionInstance.Detector);
        while (true)
        {
            var answer = await DiscoverAsync();
            if (answer.Contains(expected, StringComparison.Ordinal)) return answer;
            await Task.Delay(1, detector.Token);
        }
    }

    public void Dispose() => services.Dispose();
}
