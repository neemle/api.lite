using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-235 QA, re-check of d6d4c6e7: abort, deadline, disposal and timer behaviour of CallToken.
[Trait("Layer", "Unit")]
[Trait("Qa", "Apil235")]
public sealed class DeltaQaTests(ITestOutputHelper output)
{
    private const string Secret = "qa-callback-secret";
    private const string Failed = "A cancellation callback failed";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    public static TheoryData<string, bool> Orders => new()
    {
        { "1.1", true }, { "1.1", false }, { "2.0", true }, { "2.0", false },
    };

    private static void Throw() => throw new InvalidOperationException(Secret);

    private static async Task<(WebApplication App, HttpClient Client, PatLogCapture Logs)> Start(
        string version, Action<WebApplication> map)
    {
        var builder = WebApplication.CreateSlimBuilder();
        var logs = new PatLogCapture();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen =>
            listen.Protocols = version == "2.0" ? HttpProtocols.Http2 : HttpProtocols.Http1));
        var app = builder.Build();
        map(app);
        app.MapPost("/alive", () => "alive");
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
        };
        using var response = await client.SendAsync(request, token);
        return await response.Content.ReadAsStringAsync(token);
    }

    private static async Task Until(Func<bool> met)
    {
        using var limit = new CancellationTokenSource(Wait);
        while (!met()) await Task.Delay(10, limit.Token);
    }

    // throwsFirst: the throwing callback runs before the one that resumes the action, or after the request has ended.
    [Theory]
    [MemberData(nameof(Orders))]
    public async Task Deadline_with_a_throwing_callback_on_kestrel(string version, bool throwsFirst)
    {
        var (app, client, logs) = await Start(version, a => a.MapPost("/call", async (HttpContext c) =>
        {
            CallResult result;
            bool passed;
            using (var call = new CallToken(c, TimeSpan.FromMilliseconds(200), TimeProvider.System))
            {
                result = await ProtocolFault.GuardAsync(c, async () =>
                {
                    if (!throwsFirst) call.Token.Register(Throw);
                    var pending = Task.Delay(Timeout.InfiniteTimeSpan, call.Token);
                    if (throwsFirst) call.Token.Register(Throw);
                    await pending;
                    return new CallResult(CallStatus.Ok);
                });
                passed = call.DeadlinePassed;
            }

            await c.Response.WriteAsync($"{result.Text}|{passed}|{c.RequestAborted.IsCancellationRequested}");
        }));
        await using var disposed = app;
        using var http = client;

        var body = await Post(client, "/call").WaitAsync(Wait);
        await Until(() => logs.All.Contains(Failed, StringComparison.Ordinal));
        var alive = await Post(client, "/alive").WaitAsync(Wait);

        output.WriteLine($"QA deadline-throw {version} throwsFirst={throwsFirst}: body={body} alive={alive}");
        Assert.Equal("Internal error|True|False", body);
        Assert.Contains("alive", alive);
        Assert.Contains("Neemle.ApiLite.Protocols " + Failed, logs.All);
        Assert.Contains(Secret, logs.All);
        Assert.DoesNotContain("A protocol call failed", logs.All);
    }

    [Theory]
    [InlineData("1.1")]
    [InlineData("2.0")]
    public async Task Abort_with_a_throwing_callback_on_kestrel(string version)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ended = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (app, client, logs) = await Start(version, a => a.MapPost("/call", async (HttpContext c) =>
        {
            using var call = new CallToken(c, TimeSpan.FromMinutes(5), TimeProvider.System);
            var pending = Task.Delay(Timeout.InfiniteTimeSpan, call.Token);
            call.Token.Register(Throw);
            started.SetResult();
            try
            {
                await pending;
            }
            finally
            {
                ended.SetResult(call.CallerLeft && !call.DeadlinePassed);
            }
        }));
        await using var disposed = app;
        using var http = client;
        using var leave = new CancellationTokenSource();

        var sent = Post(client, "/call", leave.Token);
        await started.Task.WaitAsync(Wait);
        await leave.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => sent);
        var left = await ended.Task.WaitAsync(Wait);
        await Until(() => logs.All.Contains(Failed, StringComparison.Ordinal));
        var alive = await Post(client, "/alive").WaitAsync(Wait);

        output.WriteLine($"QA abort-throw {version}: left={left} alive={alive} ownLog={logs.All.Contains(Failed)}");
        Assert.True(left);
        Assert.Contains("alive", alive);
        Assert.Contains("Neemle.ApiLite.Protocols " + Failed, logs.All);
        Assert.Contains(Secret, logs.All);
    }

    [Fact]
    public async Task Disposal_waits_for_a_deadline_firing_on_the_timer()
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        var call = new CallToken(context, TimeSpan.FromMilliseconds(100), TimeProvider.System);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        call.Token.Register(() =>
        {
            running.SetResult();
            Thread.Sleep(500);
            Volatile.Write(ref finished, true);
        });

        await running.Task.WaitAsync(Wait);
        var before = Volatile.Read(ref finished);
        call.Dispose();
        var after = Volatile.Read(ref finished);

        output.WriteLine($"QA dispose-waits: before={before} after={after}");
        Assert.False(before);
        Assert.True(after);
        Assert.Equal(abort.Token, context.RequestAborted);
    }

    [Fact]
    public void A_zero_timeout_has_passed_at_once()
    {
        var context = new DefaultHttpContext();

        using var call = new CallToken(context, TimeSpan.Zero, TimeProvider.System);

        Assert.True(call.Token.IsCancellationRequested);
        Assert.True(call.DeadlinePassed);
        Assert.False(call.CallerLeft);
        Assert.Equal(call.Token, context.RequestAborted);
    }

    // Deadline, abort and disposal race each other with a throwing callback in place.
    [Fact]
    public async Task Deadline_abort_and_disposal_race()
    {
        var logs = new PatLogCapture();
        await using var services = new ServiceCollection().AddLogging(b => b.AddProvider(logs))
            .BuildServiceProvider();
        int onRegister = 0, onAbort = 0, passed = 0, disposedFirst = 0, total = 6000;

        await Parallel.ForEachAsync(
            Enumerable.Range(0, total), new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, _) =>
            {
                using var abort = new CancellationTokenSource();
                var context = new DefaultHttpContext { RequestServices = services, RequestAborted = abort.Token };
                var call = new CallToken(context, TimeSpan.FromMilliseconds(1 + (i % 4)), TimeProvider.System);
                try
                {
                    call.Token.Register(Throw);
                }
                catch (InvalidOperationException)
                {
                    Interlocked.Increment(ref onRegister);
                }
                catch (AggregateException)
                {
                    Interlocked.Increment(ref onRegister);
                }

                if (i % 7 != 0) await Task.Delay(i % 7);
                var leaving = i % 3 == 0
                    ? Task.Run(() =>
                    {
                        try
                        {
                            abort.Cancel();
                        }
                        catch (AggregateException)
                        {
                            // The server catches what an abort's callbacks throw.
                            Interlocked.Increment(ref onAbort);
                        }
                    })
                    : Task.CompletedTask;
                if (call.DeadlinePassed) Interlocked.Increment(ref passed);
                else Interlocked.Increment(ref disposedFirst);
                call.Dispose();
                await leaving;
                Assert.Equal(abort.Token, context.RequestAborted);
            });
        await Task.Delay(500);

        output.WriteLine($"QA race: total={total} passed={passed} disposedFirst={disposedFirst} "
            + $"thrownOnRegister={onRegister} thrownOnAbort={onAbort} "
            + $"logged={logs.All.Contains(Failed, StringComparison.Ordinal)}");
        Assert.True(passed > 0);
        Assert.True(disposedFirst > 0);
        Assert.DoesNotContain("ObjectDisposedException", logs.All);
    }
}
