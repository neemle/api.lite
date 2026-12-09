namespace Neemle.ApiLite.Tests;

internal sealed class FakeRandomSource : McpRandomSource
{
    private readonly byte[][] _patterns;
    private int _next;

    internal FakeRandomSource(params byte[][] patterns) => _patterns = patterns;

    internal List<int> Requested { get; } = [];

    internal override void Fill(Span<byte> destination)
    {
        Requested.Add(destination.Length);
        _patterns[_next++].CopyTo(destination);
    }
}
