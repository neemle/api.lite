using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class PollRig : IDisposable
{
    internal const string Orders = PollWire.DefaultName;
    internal const string User = EventsCoreFixtures.User;

    private readonly ServiceProvider provider;

    internal PollRig(
        Action<McpOptions>? configure = null, Action<IServiceCollection>? services = null,
        McpToolSecurity? security = null, McpEventDelivery delivery = McpEventDelivery.Poll)
    {
        var collection = new ServiceCollection().AddLogging().AddApiLite(options =>
        {
            options.Mcp.Events = true;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
            options.Mcp.EventCursorKey = EventSourceRig.Key;
            options.Mcp.TimeProvider = Clock;
            LegacyPinHost.Configure(options);
            configure?.Invoke(options.Mcp);
        });
        services?.Invoke(collection);
        provider = collection.BuildServiceProvider();
        Registry.Add(EventsCoreFixtures.Type(Orders, security, delivery));
    }

    internal ManualTimeProvider Clock { get; } = new();

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => provider.GetRequiredService<IMcpEventSource>();

    internal CancellationToken Aborted { get; set; }

    internal IServiceProvider Services => provider;

    internal static JsonElement[] Events(string body) =>
        [.. PollWire.Result(body).GetProperty("events").EnumerateArray()];

    internal static string[] Ids(string body) => [.. Events(body).Select(x => x.GetProperty("eventId").GetString()!)];

    internal async Task Publish(string id, string data = "{}", string? arguments = null, string name = Orders) =>
        await EventSourceRig.Publish(Source, name, arguments, data, id);

    internal async Task<string> From(string? arguments = null)
    {
        var more = arguments is null ? "" : "\"arguments\":" + arguments;
        var reply = await PollAsync(PollWire.Params(more: more), User);
        return PollWire.Result(reply.Body).GetProperty("cursor").GetString()!;
    }

    internal Task<(int Status, string Body)> PollAsync(
        string? parameters, string? user = User, DefaultHttpContext? context = null) =>
        CallAsync("events/poll", parameters, user, context ?? new DefaultHttpContext());

    internal Task<(int Status, string Body)> ListAsync(string? user) =>
        CallAsync("events/list", null, user, new DefaultHttpContext());

    public void Dispose() => provider.Dispose();

    private Task<(int Status, string Body)> CallAsync(
        string method, string? parameters, string? user, DefaultHttpContext context)
    {
        context.RequestServices = provider;
        context.RequestAborted = Aborted;
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        return McpDispatch.CallAsync(context, McpDispatch.Request(method, parameters), user);
    }
}
