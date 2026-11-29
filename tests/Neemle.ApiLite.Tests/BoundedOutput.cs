// APIL-29: one redirected stream of a nested process, read in fixed-size chunks (no line buffering) into a bounded
// store that keeps the most recent characters. A snapshot never waits for the stream to end.
using System.Text;

namespace Neemle.ApiLite.Tests;

internal sealed class BoundedOutput
{
    internal const int KeptCharacters = 8 * 1024;
    private const int ChunkBytes = 4096;

    private readonly object gate = new();
    private readonly StringBuilder text = new();
    private long dropped;

    private BoundedOutput(Stream stream) => Drained = Task.Run(() => Drain(stream));

    /// <summary>Completes when the stream has ended (every writer closed it) or could no longer be read.</summary>
    public Task Drained { get; }

    public static BoundedOutput Read(Stream stream) => new(stream);

    public string Snapshot()
    {
        lock (gate)
            return dropped == 0 ? text.ToString() : $"[... {dropped} earlier characters dropped]\n{text}";
    }

    private async Task Drain(Stream stream)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        var bytes = new byte[ChunkBytes];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(ChunkBytes)];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(bytes).ConfigureAwait(false)) > 0)
                Append(chars.AsSpan(0, decoder.GetChars(bytes, 0, read, chars, 0)));
            // The end of the stream completes (as U+FFFD) a sequence its last bytes left unfinished.
            Append(chars.AsSpan(0, decoder.GetChars(bytes, 0, 0, chars, 0, flush: true)));
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The stream was closed under the reader (the process was disposed): what was read is kept.
        }
    }

    private void Append(ReadOnlySpan<char> chunk)
    {
        lock (gate)
        {
            text.Append(chunk);
            if (text.Length <= KeptCharacters) return;
            var excess = text.Length - KeptCharacters;
            text.Remove(0, excess);
            dropped += excess;
        }
    }
}
