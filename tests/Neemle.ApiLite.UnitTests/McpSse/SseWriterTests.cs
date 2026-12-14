using System.Buffers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Xunit;
using static Neemle.ApiLite.Tests.BodyEvent;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SseWriterTests
{
    private const string Comment = ": keep-alive\n\n";

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91 AC1] three messages are byte-equal to the SSE frames: line breaks, "
                      + "U+2028 and text that looks like a field stay inside one data line")]
    public async Task Three_messages_are_the_golden_frames()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();

        Assert.True(await writer.WriteMessageAsync(Written("a\nb\rc\u2028d")));
        Assert.True(await writer.WriteMessageAsync(Written("x\nevent: x\nid: 1\ndata: y")));
        Assert.True(await writer.WriteMessageAsync(SseRig.Json(
            "{\r\n  \"a\": \"p\u2028q\u2029r \u20ac \u2026\",\n\"id: 1\": 2\r}")));

        GoldenJson.AssertByteExact(
            "event: message\ndata: {\"text\":\"a\\nb\\rc\\u2028d\"}\n\n"
            + "event: message\ndata: {\"text\":\"x\\nevent: x\\nid: 1\\ndata: y\"}\n\n"
            + "event: message\ndata: {  \"a\": \"p\\u2028q\\u2029r \u20ac \u2026\",\"id: 1\": 2}\n\n",
            rig.Body.Recorded.ToArray());
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91 AC2] opening sets 200 and exactly the event-stream headers, turns "
                      + "response buffering off and flushes them")]
    public async Task Opening_sets_the_headers()
    {
        var rig = new SseRig();
        var feature = new BufferingSpy(rig.Context.Features.GetRequiredFeature<IHttpResponseBodyFeature>());
        rig.Context.Features.Set<IHttpResponseBodyFeature>(feature);

        await rig.OpenedAsync();

        Assert.Equal(200, rig.Context.Response.StatusCode);
        Assert.Equal(
            ["Cache-Control: no-cache", "Content-Type: text/event-stream", "X-Accel-Buffering: no"],
            rig.Context.Response.Headers.Select(h => h.Key + ": " + h.Value).Order(StringComparer.Ordinal));
        Assert.Equal(1, feature.Disabled);
        Assert.Equal([Flush], rig.Events);
    }

    [Fact(DisplayName = "[APIL-91 AC6] each frame is written and flushed before the writer returns")]
    public async Task Each_frame_is_flushed_before_the_next_one()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();

        await writer.WriteMessageAsync(SseRig.Json("1"));
        Assert.Equal([Flush, Write, Flush], rig.Events);
        await writer.WriteMessageAsync(SseRig.Json("2"));

        Assert.Equal([Flush, Write, Flush, Write, Flush], rig.Events);
    }

    [Fact(DisplayName = "[APIL-91 AC5] a quiet stream writes one flushed comment line per interval of the time "
                      + "provider")]
    public async Task A_quiet_stream_is_kept_alive()
    {
        var rig = new SseRig();
        await rig.OpenedAsync();

        rig.Time.Advance(SseRig.Interval - TimeSpan.FromTicks(1));
        Assert.Equal("", rig.Text);
        rig.Time.Advance(TimeSpan.FromTicks(1));
        Assert.Equal(Comment, rig.Text);
        rig.Time.Advance(SseRig.Interval * 2);

        Assert.Equal(Comment + Comment + Comment, rig.Text);
        Assert.Equal([Flush, Write, Flush, Write, Flush, Write, Flush], rig.Events);
    }

    [Fact(DisplayName = "[APIL-91 AC5] a message restarts the quiet interval")]
    public async Task A_message_restarts_the_quiet_interval()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var half = SseRig.Interval / 2;

        rig.Time.Advance(half);
        await writer.WriteMessageAsync(SseRig.Json("1"));
        rig.Time.Advance(SseRig.Interval - TimeSpan.FromTicks(1));
        Assert.DoesNotContain(Comment, rig.Text, StringComparison.Ordinal);
        rig.Time.Advance(TimeSpan.FromTicks(1));

        Assert.EndsWith(Comment, rig.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-91 AC5] no comment is queued behind a frame that is still being written")]
    public async Task No_comment_waits_behind_a_frame_in_flight()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var release = new TaskCompletionSource();
        rig.Body.BeforeWrite = _ => release.Task;

        var message = writer.WriteMessageAsync(SseRig.Json("1"));
        rig.Time.Advance(SseRig.Interval * 3);
        release.SetResult();

        Assert.True(await message);
        Assert.Equal("event: message\ndata: 1\n\n", rig.Text);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a write after close is a no-op that answers closed, no comment "
                      + "follows, and a second close is harmless")]
    public async Task A_write_after_close_is_a_no_op()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();

        await writer.CloseAsync();
        await writer.CloseAsync();
        rig.Time.Advance(SseRig.Interval * 2);

        Assert.True(writer.Closed.IsCancellationRequested);
        Assert.False(await writer.WriteMessageAsync(SseRig.Json("1")));
        Assert.Equal([Flush], rig.Events);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a write after the request is aborted is a no-op that answers closed")]
    public async Task A_write_after_abort_is_a_no_op()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();

        await rig.Abort.CancelAsync();
        rig.Time.Advance(SseRig.Interval);

        Assert.True(writer.Closed.IsCancellationRequested);
        Assert.False(await writer.WriteMessageAsync(SseRig.Json("1")));
        Assert.Equal([Flush], rig.Events);
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[APIL-91] opening an aborted request answers closed and writes nothing")]
    public async Task Opening_an_aborted_request_answers_closed()
    {
        var rig = new SseRig();
        await rig.Abort.CancelAsync();
        var writer = rig.Writer();

        Assert.False(await writer.OpenAsync());

        Assert.Empty(rig.Events);
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a write the transport refuses closes the stream and cancels its "
                      + "token")]
    public async Task A_failed_write_closes_the_stream()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var attempts = 0;
        rig.Body.BeforeWrite = _ =>
        {
            attempts++;
            throw new IOException("gone");
        };

        Assert.False(await writer.WriteMessageAsync(SseRig.Json("1")));
        Assert.True(writer.Closed.IsCancellationRequested);
        Assert.False(await writer.WriteMessageAsync(SseRig.Json("2")));

        Assert.Equal(1, attempts);
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] an abort releases a write that is blocked, and it answers closed")]
    public async Task An_abort_releases_a_blocked_write()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        rig.Body.BeforeWrite = token => Task.Delay(Timeout.Infinite, token);

        var message = writer.WriteMessageAsync(SseRig.Json("1"));
        await rig.Abort.CancelAsync();

        Assert.False(await message.WaitAsync(TimeSpan.FromSeconds(10)));
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[APIL-91] close waits for the frame being written before it closes the stream")]
    public async Task Close_waits_for_the_frame_in_flight()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var release = new TaskCompletionSource();
        rig.Body.BeforeWrite = _ => release.Task;

        var message = writer.WriteMessageAsync(SseRig.Json("1"));
        var close = writer.CloseAsync();
        Assert.False(close.IsCompleted);
        Assert.False(writer.Closed.IsCancellationRequested);
        release.SetResult();

        Assert.True(await message);
        await close;
        Assert.True(writer.Closed.IsCancellationRequested);
    }

    [Fact(DisplayName = "[APIL-91] a failure that is not the transport's is the caller's to see")]
    public async Task Any_other_failure_propagates()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        rig.Body.BeforeWrite = _ => throw new InvalidOperationException("broken");

        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.WriteMessageAsync(SseRig.Json("1")));

        Assert.False(writer.Closed.IsCancellationRequested);
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a second message stays out of the body until the frame in flight "
                      + "is written")]
    public async Task Messages_are_written_one_at_a_time()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var release = new TaskCompletionSource();
        var entered = 0;
        rig.Body.BeforeWrite = _ =>
        {
            entered++;
            return release.Task;
        };

        var first = writer.WriteMessageAsync(SseRig.Json("1"));
        var second = writer.WriteMessageAsync(SseRig.Json("2"));
        Assert.Equal(1, entered);
        release.SetResult();

        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal("event: message\ndata: 1\n\nevent: message\ndata: 2\n\n", rig.Text);
        await writer.CloseAsync();
    }

    [Fact(DisplayName = "[APIL-91] close disposes the keep-alive timer")]
    public async Task Close_disposes_the_timer()
    {
        var rig = new SseRig();
        var spy = new TimerSpy(rig.Time);
        rig.Options.TimeProvider = spy;
        var writer = await rig.OpenedAsync();

        await writer.CloseAsync();

        Assert.False(spy.Timer!.Change(SseRig.Interval, SseRig.Interval));
    }

    [Fact(DisplayName = "[APIL-91] close disposes the source of the stream's token")]
    public async Task Close_disposes_the_token_source()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();

        await writer.CloseAsync();

        Assert.Throws<ObjectDisposedException>(() => writer.Closed.WaitHandle);
    }

    [Fact(DisplayName = "[SEC][UC-043] [APIL-91] a comment that fails for any other reason closes the stream, as "
                      + "no caller is there to see the failure")]
    public async Task A_failed_comment_closes_the_stream()
    {
        var rig = new SseRig();
        var writer = await rig.OpenedAsync();
        var attempts = 0;
        rig.Body.BeforeWrite = _ =>
        {
            attempts++;
            throw new InvalidOperationException("broken");
        };

        rig.Time.Advance(SseRig.Interval * 2);

        Assert.True(writer.Closed.IsCancellationRequested);
        Assert.False(await writer.WriteMessageAsync(SseRig.Json("1")));
        Assert.Equal(1, attempts);
        await writer.CloseAsync();
    }

    private static ReadOnlyMemory<byte> Written(string text)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("text", text);
            writer.WriteEndObject();
        }

        return buffer.WrittenMemory;
    }

    private sealed class TimerSpy(TimeProvider inner) : TimeProvider
    {
        internal ITimer? Timer { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Timer = inner.CreateTimer(callback, state, dueTime, period);
    }

    private sealed class BufferingSpy(IHttpResponseBodyFeature inner) : IHttpResponseBodyFeature
    {
        internal int Disabled { get; private set; }

        public Stream Stream => inner.Stream;

        public System.IO.Pipelines.PipeWriter Writer => inner.Writer;

        public void DisableBuffering() => Disabled++;

        public Task StartAsync(CancellationToken cancellationToken = default) => inner.StartAsync(cancellationToken);

        public Task SendFileAsync(
            string path, long offset, long? count, CancellationToken cancellationToken = default) =>
            inner.SendFileAsync(path, offset, count, cancellationToken);

        public Task CompleteAsync() => inner.CompleteAsync();
    }
}
