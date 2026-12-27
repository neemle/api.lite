using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The real services with Events on. The change signal is the synchronous one unless a test gives its own.
internal sealed class EventsListRig : IDisposable
{
    internal const string Events = """{"notifications":{"eventsListChanged":true}}""";

    internal const string Both = """{"notifications":{"toolsListChanged":true,"eventsListChanged":true}}""";

    internal const string EventsHonoured = """{"eventsListChanged":true}""";

    internal const string BothHonoured = """{"toolsListChanged":true,"eventsListChanged":true}""";

    private readonly ServiceProvider services;

    internal EventsListRig(
        Action<McpOptions>? configure = null, IMcpChangeSignal? signal = null, bool builtIn = false,
        Action<IServiceCollection>? change = null)
    {
        var collection = new ServiceCollection().AddLogging();
        if (!builtIn) collection.AddSingleton(signal ?? Signal);
        collection.AddApiLite(options =>
        {
            options.Mcp.TimeProvider = Time;
            options.Mcp.Events = true;
            configure?.Invoke(options.Mcp);
        });
        change?.Invoke(collection);
        services = collection.BuildServiceProvider();
        services.GetRequiredService<McpBaseCatalogue>().Bind(LegacyPinHost.Registration);
    }

    internal static Action<IServiceCollection> WithoutTools => x => x.RemoveAll<IMcpToolRegistry>();

    internal static Action<IServiceCollection> WithoutTypes => x => x.RemoveAll<IMcpEventTypeRegistry>();

    internal static Action<IServiceCollection> WithoutSignal => x => x.RemoveAll<IMcpChangeSignal>();

    internal ManualTimeProvider Time { get; } = new();

    internal SyncChangeSignal Signal { get; } = new();

    internal IServiceProvider Services => services;

    internal McpListenRegistry Registry => services.GetRequiredService<McpListenRegistry>();

    internal IMcpEventTypeRegistry Types => services.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpToolRegistry Tools => services.GetRequiredService<IMcpToolRegistry>();

    internal void Add(string name) => Types.Add(EventsCoreFixtures.Type(name));

    internal static string Notification(string id) => McpListenRig.Frame(
        "{\"jsonrpc\":\"2.0\",\"method\":\"notifications/events/list_changed\",\"params\":{"
        + PollWire.Meta(id) + "}}");

    internal async Task<McpListenCall> StartAsync(
        string parameters, string id = "1", Func<CancellationToken, Task>? gate = null)
    {
        var (context, sink, lifetime) = McpListenRig.StreamContext(services, gate);
        IResult result;
        using (var document = JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"params\":{parameters}}}"))
            result = await McpSubscriptionsListen.HandleAsync(new McpModernCall(
                context, McpSubscriptionsListen.Method, id, document.RootElement, new McpCaller(null)));
        return new McpListenCall(context, sink, lifetime, result.ExecuteAsync(context));
    }

    internal async Task<McpListenCall> OpenAsync(string parameters, string honoured, string id = "1")
    {
        var added = Registry.NextAdded;
        var call = await StartAsync(parameters, id);
        Assert.Equal(McpListenRig.Acknowledged(id, honoured), await call.Sink.NextAsync());
        call.Subscription = await added.WaitAsync(McpListenRig.Detector);
        return call;
    }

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

    public void Dispose() => services.Dispose();
}
