using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

internal sealed record WebhookHit(Dictionary<string, string> Headers, byte[] Body);

// A loopback callback endpoint that keeps what it receives and answers what the test says.
internal sealed class WebhookEndpoint : IAsyncDisposable
{
    private readonly LoopbackMcpHost host;

    private WebhookEndpoint(LoopbackMcpHost host, ConcurrentQueue<WebhookHit> hits)
    {
        this.host = host;
        Hits = hits;
    }

    internal ConcurrentQueue<WebhookHit> Hits { get; }

    internal Uri Url => new(host.BaseAddress, "/hook");

    internal static async Task<WebhookEndpoint> StartAsync(
        LoopbackTls? tls, Func<HttpContext, WebhookHit, Task>? answer = null)
    {
        var hits = new ConcurrentQueue<WebhookHit>();
        var host = await LoopbackMcpHost.StartAsync(_ => { }, app => app.Run(async context =>
        {
            using var body = new MemoryStream();
            await context.Request.Body.CopyToAsync(body);
            var headers = context.Request.Headers.ToDictionary(
                header => header.Key, header => header.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var hit = new WebhookHit(headers, body.ToArray());
            hits.Enqueue(hit);
            await (answer ?? Echo)(context, hit);
        }), tls);
        return new WebhookEndpoint(host, hits);
    }

    internal static Task Echo(HttpContext context, WebhookHit hit) =>
        context.Response.WriteAsync("{\"challenge\":\"" + Challenge(hit.Body) + "\"}");

    internal static string Challenge(ReadOnlyMemory<byte> body)
    {
        using var document = JsonDocument.Parse(body);
        return document.RootElement.GetProperty("challenge").GetString()!;
    }

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
