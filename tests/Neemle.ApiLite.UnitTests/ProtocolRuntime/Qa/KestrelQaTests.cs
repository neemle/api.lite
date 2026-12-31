using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-235 QA probes on a real Kestrel server, over HTTP/1.1 and cleartext HTTP/2.
[Trait("Layer", "Unit")]
[Trait("Qa", "Apil235")]
public sealed class KestrelQaTests(ITestOutputHelper output)
{
    private const string Secret = "Server=db;Password=qa-probe-secret";
    private const string Logged = "A protocol call failed";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    public static TheoryData<string> Versions => new() { "1.1", "2.0" };

    private sealed class Size(long bytes) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize => bytes;
    }

    private static async Task<(WebApplication App, HttpClient Client, PatLogCapture Logs)> Start(
        string version, Action<WebApplication> map, Action<KestrelServerOptions>? configure = null)
    {
        var builder = WebApplication.CreateSlimBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development });
        var logs = new PatLogCapture();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            configure?.Invoke(kestrel);
            kestrel.Listen(IPAddress.Loopback, 0, listen =>
                listen.Protocols = version == "2.0" ? HttpProtocols.Http2 : HttpProtocols.Http1);
        });
        var app = builder.Build();
        map(app);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        var client = new HttpClient
        {
            BaseAddress = new Uri(address),
            DefaultRequestVersion = version == "2.0" ? HttpVersion.Version20 : HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };
        return (app, client, logs);
    }

    private static async Task<string> Post(HttpClient client, string path, CancellationToken token = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Version = client.DefaultRequestVersion,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent([1, 2, 3]),
        };
        using var response = await client.SendAsync(request, token);
        return await response.Content.ReadAsStringAsync(token);
    }

    private static string Limits(HttpContext context, ApiLiteOptions options) => string.Create(
        CultureInfo.InvariantCulture,
        $"{context.Request.Protocol} {options.Grpc.MessageLimit(context)} {options.Soap.MessageLimit(context)}");

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Limit_on_kestrel(string version)
    {
        foreach (var (server, expected) in new (long?, long)[]
                 { (30_000_000, 30_000_000), (4321, 4321), (null, 30_000_000), (3L << 30, 3L << 30) })
        {
            var options = new ApiLiteOptions();
            var (app, client, _) = await Start(version, a =>
            {
                a.MapPost("/limit", (HttpContext c) => c.Response.WriteAsync(Limits(c, options)));
                a.MapPost("/metadata", (HttpContext c) => c.Response.WriteAsync(Limits(c, options)))
                    .WithMetadata(new Size(100));
                a.MapPost("/disabled", (HttpContext c) =>
                {
                    c.Features.Get<IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = null;
                    return c.Response.WriteAsync(Limits(c, options));
                });
            }, kestrel => kestrel.Limits.MaxRequestBodySize = server);
            await using var disposed = app;
            using var http = client;

            var plain = await Post(client, "/limit");
            var metadata = await Post(client, "/metadata");
            var disabled = await Post(client, "/disabled");

            output.WriteLine($"QA limit server={server?.ToString() ?? "null"} plain={plain} "
                + $"metadata={metadata} disabled={disabled}");
            Assert.Equal($"HTTP/{(version == "2.0" ? "2" : "1.1")} {expected} {expected}", plain);
            Assert.EndsWith(" 100 100", metadata, StringComparison.Ordinal);
            Assert.EndsWith(" 30000000 30000000", disabled, StringComparison.Ordinal);
        }
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Deadline_on_kestrel(string version)
    {
        var seen = new List<string>();
        var (app, client, logs) = await Start(version, a => a.MapPost("/call", async (HttpContext c) =>
        {
            var own = c.RequestAborted;
            CallResult result;
            bool same, passed, left;
            using (var call = new CallToken(c, TimeSpan.FromMilliseconds(300), TimeProvider.System))
            {
                same = call.Token == c.RequestAborted && call.Token != own;
                result = await ProtocolFault.GuardAsync(c, async () =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, c.RequestAborted);
                    return new CallResult(CallStatus.Ok);
                });
                passed = call.DeadlinePassed;
                left = call.CallerLeft;
            }

            var restored = c.RequestAborted == own && !own.IsCancellationRequested;
            seen.Add($"same={same} passed={passed} left={left} restored={restored} {result.Status} {result.Text}");
            await c.Response.WriteAsync("answered after the deadline", c.RequestAborted);
        }));
        await using var disposed = app;
        using var http = client;

        var body = await Post(client, "/call").WaitAsync(Wait);

        output.WriteLine($"QA deadline {version}: {seen.Single()}");
        Assert.Equal("answered after the deadline", body);
        Assert.Equal("same=True passed=True left=False restored=True Internal Internal error", seen.Single());
        Assert.DoesNotContain(Logged, logs.All);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task Abort_on_kestrel(string version)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (app, client, logs) = await Start(version, a => a.MapPost("/call", async (HttpContext c) =>
        {
            using var call = new CallToken(c, TimeSpan.FromMinutes(5), TimeProvider.System);
            var result = await ProtocolFault.GuardAsync(c, async () =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, c.RequestAborted);
                return new CallResult(CallStatus.Ok);
            });
            finished.SetResult($"token={call.Token.IsCancellationRequested} passed={call.DeadlinePassed} "
                + $"left={call.CallerLeft} {result.Status}");
        }));
        await using var disposed = app;
        using var http = client;
        using var leave = new CancellationTokenSource();

        var sent = Post(client, "/call", leave.Token);
        await started.Task.WaitAsync(Wait);
        await leave.CancelAsync();
        var seen = await finished.Task.WaitAsync(Wait);

        output.WriteLine($"QA abort {version}: {seen}");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent);
        Assert.Equal("token=True passed=False left=True Internal", seen);
        Assert.DoesNotContain(Logged, logs.All);
    }

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task No_exception_text_leaves_a_development_server(string version)
    {
        var (app, client, logs) = await Start(version, a => a.MapPost("/call", async (HttpContext c) =>
        {
            var result = await ProtocolFault.GuardAsync(c, async () =>
            {
                await Task.Yield();
                throw new AggregateException(Secret, new InvalidOperationException(Secret));
            });
            await c.Response.WriteAsync($"{result.Status}|{result.Text}|{result.Errors.Count}|"
                + $"{result.Truncated}|{result.Value?.Length ?? -1}|{c.Response.StatusCode}");
        }));
        await using var disposed = app;
        using var http = client;

        var body = await Post(client, "/call").WaitAsync(Wait);

        output.WriteLine($"QA leak {version}: {body}");
        Assert.Equal("Internal|Internal error|0|False|-1|200", body);
        Assert.Contains(Logged, logs.All);
        Assert.Contains("qa-probe-secret", logs.All);
    }

    // Observation: the quiet handling of a cancellation needs the call token to live outside the guard.
    [Fact]
    public async Task A_token_owned_inside_the_guarded_delegate_is_logged_as_a_failure()
    {
        var (app, client, logs) = await Start("1.1", a => a.MapPost("/call", async (HttpContext c) =>
        {
            var result = await ProtocolFault.GuardAsync(c, async () =>
            {
                using var call = new CallToken(c, TimeSpan.FromMilliseconds(100), TimeProvider.System);
                await Task.Delay(Timeout.InfiniteTimeSpan, call.Token);
                return new CallResult(CallStatus.Ok);
            });
            await c.Response.WriteAsync(result.Text!);
        }));
        await using var disposed = app;
        using var http = client;

        Assert.Equal("Internal error", await Post(client, "/call").WaitAsync(Wait));
        output.WriteLine($"QA inner-token logged={logs.All.Contains(Logged, StringComparison.Ordinal)}");
        Assert.Contains(Logged, logs.All);
    }

    [Fact]
    public async Task A_throwing_cancellation_callback_on_abort_leaves_the_server_up()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (app, client, _) = await Start("1.1", a =>
        {
            a.MapPost("/call", async (HttpContext c) =>
            {
                using var call = new CallToken(c, TimeSpan.FromMinutes(5), TimeProvider.System);
                await using var bad = call.Token.Register(() => throw new InvalidOperationException("qa callback"));
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, call.Token);
            });
            a.MapPost("/alive", () => "alive");
        });
        await using var disposed = app;
        using var http = client;
        using var leave = new CancellationTokenSource();

        var sent = Post(client, "/call", leave.Token);
        await started.Task.WaitAsync(Wait);
        await leave.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent);
        await Task.Delay(TimeSpan.FromSeconds(1));

        Assert.Contains("alive", await Post(client, "/alive").WaitAsync(Wait));
    }
}

// Run on its own: with a real clock, an exception of a cancellation callback leaves the deadline's timer thread.
[Trait("Qa", "Apil235Crash")]
public sealed class DeadlineCallbackCrashQaTests
{
    [Fact]
    public async Task A_throwing_cancellation_callback_on_the_deadline()
    {
        if (Environment.GetEnvironmentVariable("APIL235_QA_CRASH") != "1") return;
        using var call = new CallToken(
            new DefaultHttpContext(), TimeSpan.FromMilliseconds(100), TimeProvider.System);
        await using var bad = call.Token.Register(() => throw new InvalidOperationException("qa callback"));

        await Task.Delay(TimeSpan.FromSeconds(5));

        Console.WriteLine("QA crash probe: the process survived");
    }
}
