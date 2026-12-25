using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class PollRig : IDisposable
{
    internal const string Orders = "orders";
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

    internal IServiceProvider Services => provider;

    internal IMcpEventTypeRegistry Registry => provider.GetRequiredService<IMcpEventTypeRegistry>();

    internal IMcpEventSource Source => provider.GetRequiredService<IMcpEventSource>();

    internal CancellationToken Aborted { get; set; }

    internal static string Params(string? cursor = null, string more = "", string name = Orders) =>
        "{\"name\":" + Quoted(name) + ",\"cursor\":" + Quoted(cursor) + (more.Length == 0 ? "" : "," + more) + "}";

    internal static string Quoted(string? text) => JsonSerializer.Serialize(text);

    internal static string Failure(int code, string message) =>
        "{\"jsonrpc\":\"2.0\",\"id\":1,\"error\":{\"code\":" + code + ",\"message\":\"" + message + "\"}}";

    internal static JsonElement Result(string body)
    {
        using var document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 128 });
        Assert.True(document.RootElement.TryGetProperty("result", out var result), body);
        return result.Clone();
    }

    internal static JsonElement[] Events(string body) => [.. Result(body).GetProperty("events").EnumerateArray()];

    internal static string[] Ids(string body) => [.. Events(body).Select(x => x.GetProperty("eventId").GetString()!)];

    internal async Task Publish(string id, string data = "{}", string? arguments = null, string name = Orders) =>
        await EventSourceRig.Publish(Source, name, arguments, data, id);

    internal async Task<string> From(string? arguments = null)
    {
        var more = arguments is null ? "" : "\"arguments\":" + arguments;
        var reply = await PollAsync(Params(more: more), User);
        return Result(reply.Body).GetProperty("cursor").GetString()!;
    }

    internal Task<(int Status, string Body)> PollAsync(
        string? parameters, string? user = User, string[]? names = null, DefaultHttpContext? context = null) =>
        CallAsync("events/poll", parameters, user, names ?? [Orders], context ?? new DefaultHttpContext());

    internal Task<(int Status, string Body)> ListAsync(string? user) =>
        CallAsync("events/list", null, user, [], new DefaultHttpContext());

    public void Dispose() => provider.Dispose();

    private async Task<(int Status, string Body)> CallAsync(
        string method, string? parameters, string? user, string[] names, DefaultHttpContext context)
    {
        context.RequestServices = provider;
        context.RequestAborted = Aborted;
        context.Request.Headers["Mcp-Name"] = names;
        if (context.Response.Body is not MemoryStream) context.Response.Body = new MemoryStream();
        provider.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var tail = parameters is null ? "" : ",\"params\":" + parameters;
        using var request = JsonDocument.Parse($"{{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"{method}\"{tail}}}");
        Assert.True(provider.GetRequiredService<McpModernMethodTable>().TryGet(method, out var handler), method);
        var call = new McpModernCall(context, method, "1", request.RootElement, new McpCaller(user));
        await (await handler(call)).ExecuteAsync(context);
        return (context.Response.StatusCode,
            Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()));
    }
}
