using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-235 QA, re-check of ffb6f71d: one cancel method for abort and deadline.
[Trait("Layer", "Unit")]
[Trait("Qa", "Apil235")]
public sealed class RoundThreeQaTests(ITestOutputHelper output)
{
    private const string Secret = "qa-callback-secret";
    private const string Failed = "A cancellation callback failed";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    private static void Throw() => throw new InvalidOperationException(Secret);

    private sealed class BrokenLogging : ILoggerProvider, ILogger
    {
        public int Calls;

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Interlocked.Increment(ref Calls);
            throw new InvalidOperationException("broken logger");
        }

        public void Dispose()
        {
        }
    }

    // The framework's request timeout replaces RequestAborted and cancels it from its own timer.
    [Theory]
    [InlineData("1.1")]
    [InlineData("2.0")]
    public async Task Request_timeout_middleware_with_a_throwing_callback(string version)
    {
        var builder = WebApplication.CreateSlimBuilder();
        var logs = new PatLogCapture();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Services.AddRequestTimeouts();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0, listen =>
            listen.Protocols = version == "2.0" ? HttpProtocols.Http2 : HttpProtocols.Http1));
        await using var app = builder.Build();
        app.UseRequestTimeouts();
        app.MapPost("/call", async (HttpContext c) =>
        {
            var replaced = c.RequestAborted;
            string seen;
            using (var call = new CallToken(c, TimeSpan.FromMinutes(5), TimeProvider.System))
            {
                call.Token.Register(Throw);
                var result = await ProtocolFault.GuardAsync(c, async () =>
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, c.RequestAborted);
                    return new CallResult(CallStatus.Ok);
                });
                seen = $"left={call.CallerLeft} passed={call.DeadlinePassed} {result.Status}";
            }

            seen += $" restored={c.RequestAborted == replaced}";
            await c.Response.WriteAsync(seen, CancellationToken.None);
        }).WithRequestTimeout(TimeSpan.FromMilliseconds(300));
        app.MapPost("/alive", () => "alive");
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient
        {
            BaseAddress = new Uri(address),
            DefaultRequestVersion = version == "2.0" ? HttpVersion.Version20 : HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionExact,
        };

        using var response = await client.PostAsync("/call", null).WaitAsync(Wait);
        var body = await response.Content.ReadAsStringAsync();
        using var after = await client.PostAsync("/alive", null).WaitAsync(Wait);
        var alive = await after.Content.ReadAsStringAsync();

        output.WriteLine($"QA request-timeout {version}: {(int)response.StatusCode} {body} alive={alive}");
        Assert.Equal("left=True passed=False Internal restored=True", body);
        Assert.Contains("alive", alive);
        Assert.Contains("Neemle.ApiLite.Protocols " + Failed, logs.All);
        Assert.Contains(Secret, logs.All);
        Assert.DoesNotContain("A protocol call failed", logs.All);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_broken_logger_keeps_nothing_from_being_cancelled_and_nothing_escapes(bool byAbort)
    {
        var broken = new BrokenLogging();
        await using var services = new ServiceCollection().AddLogging(b => b.AddProvider(broken))
            .BuildServiceProvider();
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestServices = services, RequestAborted = abort.Token };
        using var call = new CallToken(
            context, byAbort ? TimeSpan.FromMinutes(5) : TimeSpan.FromMilliseconds(500), TimeProvider.System);
        var ran = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        call.Token.Register(ran.SetResult);
        call.Token.Register(Throw);

        Exception? escaped = null;
        if (byAbort) escaped = Record.Exception(abort.Cancel);
        await ran.Task.WaitAsync(Wait);
        await Task.Delay(300);

        output.WriteLine($"QA broken-logger byAbort={byAbort}: logCalls={broken.Calls} escaped={escaped?.GetType().Name}");
        Assert.Null(escaped);
        Assert.Equal(1, broken.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Disposal_waits_for_callbacks_on_another_thread(bool byAbort)
    {
        using var abort = new CancellationTokenSource();
        var context = new DefaultHttpContext { RequestAborted = abort.Token };
        var call = new CallToken(
            context, byAbort ? TimeSpan.FromMinutes(5) : TimeSpan.FromMilliseconds(100), TimeProvider.System);
        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finished = false;
        call.Token.Register(() =>
        {
            running.SetResult();
            Thread.Sleep(500);
            Volatile.Write(ref finished, true);
        });

        var leaving = byAbort ? Task.Run(abort.Cancel) : Task.CompletedTask;
        await running.Task.WaitAsync(Wait);
        var before = Volatile.Read(ref finished);
        call.Dispose();
        var after = Volatile.Read(ref finished);
        await leaving.WaitAsync(Wait);

        output.WriteLine($"QA dispose-waits byAbort={byAbort}: before={before} after={after}");
        Assert.False(before);
        Assert.True(after);
        Assert.Equal(abort.Token, context.RequestAborted);
    }

    // The abort comes from a timer of its own, as a request timeout does: an exception there would end the process.
    [Fact]
    public async Task Abort_from_a_timer_deadline_and_disposal_race()
    {
        var logs = new PatLogCapture();
        await using var services = new ServiceCollection().AddLogging(b => b.AddProvider(logs))
            .BuildServiceProvider();
        int byAbort = 0, byDeadline = 0, both = 0, neither = 0, twice = 0, total = 6000;

        await Parallel.ForEachAsync(
            Enumerable.Range(0, total), new ParallelOptions { MaxDegreeOfParallelism = 32 }, async (i, _) =>
            {
                // Long enough for the callback to be registered first, or the registration runs it at once.
                var due = TimeSpan.FromMilliseconds(20 + (i % 3));
                using var abort = new CancellationTokenSource(TimeSpan.FromMilliseconds(20 + (i / 3 % 3)));
                var context = new DefaultHttpContext { RequestServices = services, RequestAborted = abort.Token };
                var call = new CallToken(context, due, TimeProvider.System);
                var runs = 0;
                try
                {
                    call.Token.Register(() =>
                    {
                        Interlocked.Increment(ref runs);
                        Throw();
                    });
                }
                catch (InvalidOperationException)
                {
                }
                catch (AggregateException)
                {
                }

                await Task.Delay(i % 5 == 0 ? 20 + (i % 4) : 60);
                var aborted = call.CallerLeft;
                var passed = call.DeadlinePassed;
                call.Dispose();
                if (aborted && passed) Interlocked.Increment(ref both);
                else if (aborted) Interlocked.Increment(ref byAbort);
                else if (passed) Interlocked.Increment(ref byDeadline);
                else Interlocked.Increment(ref neither);
                if (Volatile.Read(ref runs) > 1) Interlocked.Increment(ref twice);
                Assert.Equal(abort.Token, context.RequestAborted);
            });
        await Task.Delay(1000);

        output.WriteLine($"QA race3: total={total} both={both} abortOnly={byAbort} deadlineOnly={byDeadline} "
            + $"neither={neither} ranTwice={twice}");
        Assert.True(both > 0);
        Assert.Equal(0, twice);
        Assert.DoesNotContain("ObjectDisposedException", logs.All);
    }
}
