namespace Neemle.ApiLite.Tests;

public sealed class RecordingResponseBody : Stream
{
    private readonly object _gate = new();
    private readonly List<BodyEvent> _events = [];
    private readonly List<byte[]> _chunks = [];

    public IReadOnlyList<BodyEvent> Events
    {
        get
        {
            lock (_gate) return [.. _events];
        }
    }

    public IReadOnlyList<byte[]> Chunks
    {
        get
        {
            lock (_gate) return [.. _chunks];
        }
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public byte[] ToArray() => [.. Chunks.SelectMany(chunk => chunk)];

    public override void Write(byte[] buffer, int offset, int count) => RecordWrite(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer) => RecordWrite(buffer);

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        RecordWrite(buffer.AsSpan(offset, count));
        return Task.CompletedTask;
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        RecordWrite(buffer.Span);
        return ValueTask.CompletedTask;
    }

    public override void Flush() => RecordFlush();

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        RecordFlush();
        return Task.CompletedTask;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    private void RecordWrite(ReadOnlySpan<byte> buffer)
    {
        lock (_gate)
        {
            _events.Add(BodyEvent.Write);
            _chunks.Add(buffer.ToArray());
        }
    }

    private void RecordFlush()
    {
        lock (_gate) _events.Add(BodyEvent.Flush);
    }
}
