using Microsoft.AspNetCore.Http;

namespace Neemle.ApiLite.Tests;

// What the server's request stream does when a body is larger than its limit: reading it throws the server's own
// bad-request exception, which the library must let propagate so the host answers 413. It delivers the bytes it was
// given first, one per read (a limit that trips late, after part of the body was read), and then throws; with none it
// throws on the first read (a limit that trips early).
internal sealed class SecLimitedStream(byte[]? delivered = null) : Stream
{
    private int _sent;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        if (delivered is null || _sent >= delivered.Length) throw TooLarge();
        buffer[offset] = delivered[_sent++];
        return 1;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (delivered is null || _sent >= delivered.Length) throw TooLarge();
        buffer.Span[0] = delivered[_sent++];
        return new ValueTask<int>(1);
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private static BadHttpRequestException TooLarge() =>
        new("Request body too large.", StatusCodes.Status413PayloadTooLarge);
}
