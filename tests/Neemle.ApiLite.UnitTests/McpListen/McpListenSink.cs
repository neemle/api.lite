using System.Text;
using System.Threading.Channels;

namespace Neemle.ApiLite.Tests;

internal sealed class McpListenSink : Stream
{
    private readonly Channel<string> frames = Channel.CreateUnbounded<string>();

    internal Func<CancellationToken, Task> Gate { get; set; } = _ => Task.CompletedTask;

    internal Func<CancellationToken, Task> FlushGate { get; set; } = _ => Task.CompletedTask;

    internal int Unread => frames.Reader.Count;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    internal async Task<string> NextAsync()
    {
        using var detector = new CancellationTokenSource(McpListenRig.Detector);
        return await frames.Reader.ReadAsync(detector.Token);
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        await Gate(cancellationToken);
        frames.Writer.TryWrite(Encoding.UTF8.GetString(buffer.Span));
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => FlushGate(cancellationToken);

    public override void Flush() => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
