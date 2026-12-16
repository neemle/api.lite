namespace Neemle.ApiLite.Tests;

internal sealed class ProgressFailingBody(Func<Exception> failure, int skip = 0, int count = int.MaxValue) : Stream
{
    private readonly RecordingResponseBody inner = new();

    private int operations;

    internal RecordingResponseBody Recorded => inner;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    internal static Exception Of(string kind) => kind switch
    {
        nameof(InvalidOperationException) => new InvalidOperationException("planted"),
        nameof(NullReferenceException) => new NullReferenceException("planted"),
        nameof(ArgumentException) => new ArgumentException("planted"),
        nameof(ObjectDisposedException) => new ObjectDisposedException("planted"),
        nameof(OperationCanceledException) => new OperationCanceledException("planted"),
        _ => new Exception("planted"),
    };

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Fail();
        return inner.WriteAsync(buffer, cancellationToken);
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        Fail();
        return Task.CompletedTask;
    }

    public override void Flush() => Fail();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private void Fail()
    {
        var at = operations++;
        if (at >= skip && at - skip < count) throw failure();
    }
}
