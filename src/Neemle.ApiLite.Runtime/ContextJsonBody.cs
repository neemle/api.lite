using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Neemle.ApiLite;

[EditorBrowsable(EditorBrowsableState.Never)]
public static class ContextJsonBody
{
    private const string NotValidText = "The request body holds text that is not valid.";

    private static readonly JsonDocumentOptions Lenient =
        new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = int.MaxValue };

    public static bool HasKnownCharset(HttpRequest request) =>
        RequestBody.TryCharset(request.ContentType, lenient: false, out _);

    public static bool HasReadableCharset(HttpRequest request) =>
        RequestBody.TryCharset(request.ContentType, lenient: true, out _);

    public static async Task CheckAsync(HttpRequest request, JsonTypeInfo body)
    {
        var sent = new MemoryStream();
        await request.Body.CopyToAsync(sent, request.HttpContext.RequestAborted);
        sent.Position = 0;
        request.Body = sent;
        RequestBody.TryCharset(request.ContentType, lenient: false, out var charset);
        UnquoteCharset(request);
        var utf8 = RequestBody.Utf8Text(sent.ToArray(), charset) ?? throw new JsonException(NotValidText);
        using var document = JsonDocument.Parse(utf8, Lenient);
        if (!JsonText.IsWellFormed(document.RootElement)) throw new JsonException(NotValidText);
        ContextJsonNumbers.RequireFinite(document.RootElement, body);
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
