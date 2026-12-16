using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal sealed class ProgressRig : IAsyncDisposable
{
    internal static readonly TimeSpan Detector = TimeSpan.FromSeconds(10);

    private readonly LoopbackMcpHost host;

    private readonly HttpClient client;

    private readonly Channel<bool> ended;

    private readonly System.Collections.Concurrent.ConcurrentQueue<McpListenHttpStream> streams = new();

    private ProgressRig(LoopbackMcpHost host, ManualTimeProvider time, Channel<bool> ended)
    {
        this.host = host;
        this.ended = ended;
        Time = time;
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = Detector };
    }

    internal ManualTimeProvider Time { get; }

    internal Uri BaseAddress => host.BaseAddress;

    internal IMcpToolRegistry Registry => host.Services.GetRequiredService<IMcpToolRegistry>();

    internal McpStreamBudget Budget => host.Services.GetRequiredService<McpStreamBudget>();

    internal static async Task<ProgressRig> StartAsync(
        Action<McpOptions>? configure = null, bool users = false, Action<IServiceCollection>? extra = null)
    {
        var time = new ManualTimeProvider();
        var ended = Channel.CreateUnbounded<bool>();
        var started = await LoopbackMcpHost.StartAsync(
            (IServiceCollection services) => Register(services, time, configure, users, extra),
            (WebApplication app) => Route(app, ended));
        return new ProgressRig(started, time, ended);
    }

    internal static HttpRequestMessage Call(
        string tool, string? token = "\"tok\"", string? accept = "text/event-stream", string? user = null,
        string id = "5")
    {
        var meta = token is null ? "" : ",\"_meta\":{\"progressToken\":" + token + "}";
        var body = "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":{\"name\":\""
            + tool + "\",\"arguments\":{}" + meta + "}}";
        var request = ToolsCallRig.ModernRequest(body, tool, user);
        if (accept is not null) request.Headers.TryAddWithoutValidation("Accept", accept);
        return request;
    }

    internal static HttpRequestMessage LegacyCall(string tool, string token, string accept)
    {
        var body = "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
            + "\",\"arguments\":{},\"_meta\":{\"progressToken\":" + token + "}}}";
        var request = ToolsCallRig.Legacy(body);
        request.Headers.TryAddWithoutValidation("Accept", accept);
        return request;
    }

    internal void Add(string name, Func<McpToolInvocation, Task<string>> handler) =>
        Registry.Add(McpWiringProbe.Runtime(name, handler: handler));

    internal async Task<WireReply> SendAsync(HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }

    internal async Task<McpListenHttpStream> OpenAsync(HttpRequestMessage request)
    {
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        var stream = new McpListenHttpStream(response, new StreamReader(await response.Content.ReadAsStreamAsync()));
        streams.Enqueue(stream);
        return stream;
    }

    internal async Task EndedAsync()
    {
        using var detector = new CancellationTokenSource(Detector);
        await ended.Reader.ReadAsync(detector.Token);
    }

    internal AbortableRequest Start(HttpRequestMessage request) => new AbortableClient(host.BaseAddress).Start(request);

    private static void Register(
        IServiceCollection services, ManualTimeProvider time, Action<McpOptions>? configure, bool users,
        Action<IServiceCollection>? extra)
    {
        if (users) services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
        extra?.Invoke(services);
        services.AddApiLite(options =>
        {
            LegacyPinHost.Configure(options);
            options.Mcp.Eras = McpEras.Both;
            options.Mcp.TimeProvider = time;
            configure?.Invoke(options.Mcp);
        });
    }

    private static void Route(WebApplication app, Channel<bool> ended)
    {
        app.Use((context, next) => Ending(context, next, ended));
        McpEndpoint.Map(app, LegacyPinHost.Registration, app.Services.GetRequiredService<ApiLiteOptions>());
    }

    private static async Task Ending(HttpContext context, RequestDelegate next, Channel<bool> ended)
    {
        try
        {
            await next(context);
        }
        finally
        {
            ended.Writer.TryWrite(true);
        }
    }

    internal static string Frame(string json) => "event: message\ndata: " + json + "\n\n";

    internal static string Result(string id, string text) => Frame(
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"result\":{\"resultType\":\"complete\",\"content\":"
        + "[{\"type\":\"text\",\"text\":\"" + text + "\"}]}}");

    internal static string Notification(string token, string progress, string? total = null, string? message = null) =>
        Frame("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/progress\",\"params\":{\"progressToken\":" + token
            + ",\"progress\":" + progress + (total is null ? "" : ",\"total\":" + total)
            + (message is null ? "" : ",\"message\":\"" + message + "\"") + "}}");

    public async ValueTask DisposeAsync()
    {
        foreach (var stream in streams) stream.Dispose();
        client.Dispose();
        await host.DisposeAsync();
    }
}
