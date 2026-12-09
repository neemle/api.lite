using System.Security.Cryptography;

namespace Neemle.ApiLite;

internal abstract class McpRandomSource
{
    internal static McpRandomSource Default { get; } = new CryptoRandomSource();

    internal abstract void Fill(Span<byte> destination);

    private sealed class CryptoRandomSource : McpRandomSource
    {
        internal override void Fill(Span<byte> destination) => RandomNumberGenerator.Fill(destination);
    }
}
