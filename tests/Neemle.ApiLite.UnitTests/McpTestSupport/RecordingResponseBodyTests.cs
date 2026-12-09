using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RecordingResponseBodyTests
{
    [Fact(DisplayName = "[APIL-172] write, flush, write is recorded as the ordered events [Write, Flush, Write]")]
    public void Write_flush_write_is_recorded_in_order()
    {
        var body = new RecordingResponseBody();

        body.Write("one"u8.ToArray(), 0, 3);
        body.Flush();
        body.Write("two"u8.ToArray(), 0, 3);

        Assert.Equal(new[] { BodyEvent.Write, BodyEvent.Flush, BodyEvent.Write }, body.Events);
        Assert.Equal("onetwo", Encoding.UTF8.GetString(body.ToArray()));
    }

    [Fact(DisplayName = "[APIL-172] every write and flush form is recorded in call order with the bytes it was given")]
    public async Task Every_form_is_recorded_in_call_order()
    {
        var body = new RecordingResponseBody();

        body.Write([9, (byte)'a', 9], 1, 1);
        body.Flush();
        body.Write("b"u8);
        await body.FlushAsync();
        await body.WriteAsync("c"u8.ToArray(), 0, 1, CancellationToken.None);
        await body.WriteAsync("d"u8.ToArray().AsMemory());

        var expected = new[] { BodyEvent.Write, BodyEvent.Flush, BodyEvent.Write, BodyEvent.Flush, BodyEvent.Write,
            BodyEvent.Write };
        Assert.Equal(expected, body.Events);
        Assert.Equal(new[] { "a", "b", "c", "d" }, body.Chunks.Select(chunk => Encoding.UTF8.GetString(chunk)));
        Assert.Equal("abcd", Encoding.UTF8.GetString(body.ToArray()));
    }

    [Fact(DisplayName = "[APIL-172] a recorded chunk is a copy: reusing the caller's buffer changes nothing recorded")]
    public void A_recorded_chunk_is_a_copy_of_the_buffer()
    {
        var body = new RecordingResponseBody();
        var buffer = "a"u8.ToArray();

        body.Write(buffer, 0, 1);
        buffer[0] = (byte)'b';
        body.Write(buffer, 0, 1);
        buffer[0] = (byte)'c';
        body.Write(buffer, 0, 1);

        Assert.Equal(new[] { "a", "b", "c" }, body.Chunks.Select(chunk => Encoding.UTF8.GetString(chunk)));
    }

    [Fact(DisplayName = "[APIL-172] the event and chunk lists read are snapshots that later writes do not change")]
    public void Reads_are_snapshots()
    {
        var body = new RecordingResponseBody();
        body.Write("a"u8);
        body.Flush();
        body.Write("b"u8);
        var events = body.Events;
        var chunks = body.Chunks;

        body.Flush();
        body.Write("c"u8);

        Assert.Equal(3, events.Count);
        Assert.Equal(2, chunks.Count);
        Assert.Equal(5, body.Events.Count);
        Assert.Equal(3, body.Chunks.Count);
    }

    [Fact(DisplayName = "[APIL-172] the recorder is a write-only stream: reading, seeking and sizing are refused")]
    public void The_recorder_is_write_only()
    {
        var body = new RecordingResponseBody();

        Assert.True(body.CanWrite);
        Assert.False(body.CanRead);
        Assert.False(body.CanSeek);
        Assert.Throws<NotSupportedException>(() => body.Length);
        Assert.Throws<NotSupportedException>(() => body.Position);
        Assert.Throws<NotSupportedException>(() => body.Position = 0);
        Assert.Throws<NotSupportedException>(() => body.Read(new byte[1], 0, 1));
        Assert.Throws<NotSupportedException>(() => body.Seek(0, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => body.SetLength(0));
    }
}
