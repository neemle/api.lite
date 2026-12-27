using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PushReviewSourceLifetimeTests
{
    private sealed class ControlledSource : IMcpEventSource
    {
        internal TaskCompletionSource Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TaskCompletionSource<McpEventBatch> Release { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ValueTask<McpEventOccurrence> PublishAsync(
            McpEventPublication publication,
            CancellationToken cancellationToken = default)
        {
            throw new NotSupportedException();
        }

        public ValueTask<McpEventBatch> ReadAsync(
            McpEventRead read,
            CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();

            return new ValueTask<McpEventBatch>(Release.Task);
        }
    }

    // 803 provenance: APIL-116, pass FULL, round 2.
    [Fact(DisplayName = "[SEC][UC-045] [APIL-116 AC5] application stopping ends a first read "
        + "of a source that ignores its token")]
    public async Task Shutdown_finishes_pending_initial_read()
    {
        var source = new ControlledSource();

        using var rig = new PushRig(
            options => options.MaxStreams = 1,
            services =>
                services.AddSingleton<IMcpEventSource>(source));

        var call = await rig.StartAsync(new PushAsk(Params()));

        try
        {
            await source.Entered.Task.WaitAsync(
                McpListenRig.Detector);

            await rig.Stopping.CancelAsync();

            await call.EndedAsync();

            Assert.Equal(Completed("1"), await call.Sink.NextAsync());
            Assert.Equal(0, rig.Budget.Taken);
            Assert.Equal(0, rig.Streams.Count);
        }
        finally
        {
            call.Lifetime.Disconnect();
            source.Release.TrySetResult(PushRig.Batch("c"));

            await call.Run.WaitAsync(McpListenRig.Detector);
        }
    }
}
