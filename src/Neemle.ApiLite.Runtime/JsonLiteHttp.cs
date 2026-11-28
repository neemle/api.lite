using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// The request-body half of JSON at the HTTP boundary: the generated endpoint reads its body through the json.lite codec
// this assembly's generator registered for T.
public static class JsonLiteHttp
{
    public const string ContentType = "application/json; charset=utf-8";

    // Reads the whole body and decodes it as one JSON value. A UTF-8 byte order mark is skipped, as a streamed
    // System.Text.Json read skips it. Malformed input, a wrong token and an empty body all throw JsonException.
    public static async Task<T> ReadBodyAsync<T>(HttpRequest request)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, request.HttpContext.RequestAborted);
        ReadOnlySpan<byte> bytes = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) bytes = bytes[3..];
        return JsonCodec<T>.Deserialize(bytes);
    }
}
