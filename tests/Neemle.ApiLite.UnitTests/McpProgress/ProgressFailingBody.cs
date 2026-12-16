namespace Neemle.ApiLite.Tests;

internal sealed class ProgressFailingBody(Func<Exception> failure) : Stream
{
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

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        throw failure();

    public override Task FlushAsync(CancellationToken cancellationToken) => throw failure();

    public override void Flush() => throw failure();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw failure();
}
