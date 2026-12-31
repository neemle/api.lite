using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Neemle.ApiLite;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class ContextJsonBody
{
    public static bool HasKnownCharset(HttpRequest request) =>
        RequestBody.TryCharset(request.ContentType, lenient: false, out _);

    public static bool HasReadableCharset(HttpRequest request) =>
        RequestBody.TryCharset(request.ContentType, lenient: true, out _);

    public static async Task CheckAsync(HttpRequest request, JsonTypeInfo body)
    {
        var sent = await RequestBody.BufferAsync(request);
        RequestBody.TryCharset(request.ContentType, lenient: false, out var charset);
        UnquoteCharset(request);
        Check(RequestBody.Utf8Text(sent, charset), body);
    }

    // The check of CheckAsync and then the read by the context, for a request body that is already UTF-8 bytes.
    public static T? Read<T>(byte[] utf8, JsonTypeInfo<T> body)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        ArgumentNullException.ThrowIfNull(body);
        var text = RequestBody.Utf8Text(utf8);
        Check(text, body);
        return JsonSerializer.Deserialize(text, body);
    }

    private static void Check(byte[]? utf8, JsonTypeInfo body)
    {
        if (utf8 is null) throw new JsonException(JsonText.NotValidText);
        using var document = JsonDocument.Parse(utf8, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = body.Options.MaxDepth,
        });
        if (!JsonText.IsWellFormed(document.RootElement)) throw new JsonException(JsonText.NotValidText);
        ContextJsonWalk.Check(document.RootElement, body);
    }

    private static void UnquoteCharset(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type)) return;
        var charset = HeaderUtilities.RemoveQuotes(type.Charset);
        if (charset == type.Charset) return;
        type.Charset = charset;
        request.ContentType = type.ToString();
    }
}
