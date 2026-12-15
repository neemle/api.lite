namespace Neemle.ApiLite.Tests;

internal sealed class FixedRandomSource(byte first) : McpRandomSource
{
    internal byte[] Bytes { get; } = [.. Enumerable.Range(first, 16).Select(x => (byte)x)];

    internal List<int> Asked { get; } = [];

    internal override void Fill(Span<byte> destination)
    {
        Asked.Add(destination.Length);
        Bytes.AsSpan(0, destination.Length).CopyTo(destination);
    }
}
