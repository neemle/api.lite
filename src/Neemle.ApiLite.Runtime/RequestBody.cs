using System.Text;
using System.Text.Unicode;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Neemle.ApiLite;

// A request body as the bytes JsonDocument can read without a later non-JSON exception. The document reads strings
// lazily, so bytes that are not UTF-8 parse and then throw InvalidOperationException from the first GetString, which
// no caller of the library expects; such a body is reported as null so the caller answers it as it answers a body that
// is not JSON. A UTF-8 byte order mark is skipped. The server's own body-size exception propagates from the read.
internal static class RequestBody
{
    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    internal static async Task<byte[]?> ReadUtf8Async(
        Stream body, CancellationToken cancellationToken, Encoding? charset = null)
    {
        using var buffer = new MemoryStream();
        return await TryCopyAsync(body, buffer, cancellationToken) ? Utf8Text(buffer.ToArray(), charset) : null;
    }

    // The request body as bytes, left readable from its start for the reader that follows.
    internal static async Task<byte[]> BufferAsync(HttpRequest request)
    {
        var sent = new MemoryStream();
        if (!await TryCopyAsync(request.Body, sent, request.HttpContext.RequestAborted)) sent.SetLength(0);
        sent.Position = 0;
        request.Body = sent;
        return sent.ToArray();
    }

    private static async Task<bool> TryCopyAsync(Stream body, Stream into, CancellationToken cancellationToken)
    {
        try
        {
            await body.CopyToAsync(into, cancellationToken);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    internal static async Task<byte[]?> ReadDeclaredAsync(HttpRequest request, CancellationToken cancellationToken) =>
        TryCharset(request.ContentType, lenient: true, out var charset)
            ? await ReadUtf8Async(request.Body, cancellationToken, charset)
            : null;

    internal static bool TryCharset(string? contentType, bool lenient, out Encoding? charset)
    {
        charset = null;
        if (!MediaTypeHeaderValue.TryParse(contentType, out var type) || !type.Charset.HasValue) return true;
        var name = HeaderUtilities.RemoveQuotes(type.Charset).Value;
        if (lenient && string.Equals(name, "utf8", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            charset = Encoding.GetEncoding(name!, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return true;
        }
        catch (Exception failure) when (failure is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    internal static byte[]? Utf8Text(byte[] bytes, Encoding? charset = null)
    {
        if (charset is not null && charset.CodePage != Encoding.UTF8.CodePage)
        {
            try
            {
                bytes = Encoding.UTF8.GetBytes(charset.GetString(bytes));
            }
            catch (DecoderFallbackException)
            {
                return null;
            }
        }

        if (bytes.AsSpan().StartsWith(ByteOrderMark)) bytes = bytes[3..];
        return Utf8.IsValid(bytes) ? bytes : null;
    }
}
