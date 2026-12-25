using System.Text.Unicode;

namespace Neemle.ApiLite;

// A request body as the bytes JsonDocument can read without a later non-JSON exception. The document reads strings
// lazily, so bytes that are not UTF-8 parse and then throw InvalidOperationException from the first GetString, which
// no caller of the library expects; such a body is reported as null so the caller answers it as it answers a body that
// is not JSON. A UTF-8 byte order mark is skipped. The server's own body-size exception propagates from the read.
internal static class RequestBody
{
    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    internal static async Task<byte[]?> ReadUtf8Async(Stream body, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await body.CopyToAsync(buffer, cancellationToken);
        return Utf8Text(buffer.ToArray());
    }

    internal static byte[]? Utf8Text(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(ByteOrderMark)) bytes = bytes[3..];
        return Utf8.IsValid(bytes) ? bytes : null;
    }
}
