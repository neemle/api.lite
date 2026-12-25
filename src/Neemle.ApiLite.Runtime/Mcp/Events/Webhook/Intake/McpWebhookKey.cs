using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Neemle.ApiLite;

// The subscription id: 'sub_' and 16 bytes of SHA-256 over the four parts, each with its length before it, so no two
// sets of parts give the same bytes.
internal static class McpWebhookKey
{
    private const string Prefix = "sub_";
    private const int IdBytes = 16;

    internal static string Id(string principal, string url, string name, string arguments)
    {
        using var stream = new MemoryStream();
        Span<byte> length = stackalloc byte[sizeof(int)];
        foreach (var part in new[] { principal, url, name, arguments })
        {
            var bytes = Encoding.UTF8.GetBytes(part);
            BinaryPrimitives.WriteInt32BigEndian(length, bytes.Length);
            stream.Write(length);
            stream.Write(bytes);
        }

        return Prefix + McpBase64Url.Encode(SHA256.HashData(stream.ToArray()).AsSpan(0, IdBytes));
    }
}
