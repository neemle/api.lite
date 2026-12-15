namespace Neemle.ApiLite;

internal sealed class McpInstanceIdSource : McpRandomSource
{
    internal static McpInstanceIdSource Shared { get; } = new();

    internal override void Fill(Span<byte> destination) => Guid.NewGuid().TryWriteBytes(destination);
}
