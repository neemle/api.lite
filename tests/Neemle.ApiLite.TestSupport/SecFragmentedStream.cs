namespace Neemle.ApiLite.Tests;

// A request stream that is not seekable and hands a body over in pieces of at most `chunk` bytes, the way a socket
// does, so a multibyte character can arrive split across two reads. Reads counts the calls made, so a test can prove a
// body was never touched.
internal sealed class SecFragmentedStream(byte[] body, int chunk) : Stream
{
    private int _read;

    public int Reads { get; private set; }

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
        Reads++;
        var take = Math.Min(Math.Min(chunk, count), body.Length - _read);
        Array.Copy(body, _read, buffer, offset, take);
        _read += take;
        return take;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Reads++;
        cancellationToken.ThrowIfCancellationRequested();
        var take = Math.Min(Math.Min(chunk, buffer.Length), body.Length - _read);
        body.AsMemory(_read, take).CopyTo(buffer);
        _read += take;
        return new ValueTask<int>(take);
    }

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
