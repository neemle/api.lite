using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal sealed class SseRig
{
    internal static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    internal SseRig()
    {
        var options = new ApiLiteOptions();
        options.Mcp.TimeProvider = Time;
        options.Mcp.KeepAlive = Interval;
        Options = options.Mcp;
        Context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton(options).BuildServiceProvider(),
            RequestAborted = Abort.Token,
        };
        Context.Response.Body = Body;
    }

    internal ManualTimeProvider Time { get; } = new();

    internal CancellationTokenSource Abort { get; } = new();

    internal SseBody Body { get; } = new();

    internal McpOptions Options { get; }

    internal DefaultHttpContext Context { get; }

    internal IReadOnlyList<BodyEvent> Events => Body.Recorded.Events;

    internal string Text => Encoding.UTF8.GetString(Body.Recorded.ToArray());

    internal McpSseWriter Writer() => new(Context.Response, Options, Context.RequestAborted);

    internal async Task<McpSseWriter> OpenedAsync()
    {
        var writer = Writer();
        Assert.True(await writer.OpenAsync());
        return writer;
    }

    internal static ReadOnlyMemory<byte> Json(string json) => Encoding.UTF8.GetBytes(json);
}
