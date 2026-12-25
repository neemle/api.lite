using System.ComponentModel;
using System.Text;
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

    public static bool HasKnownCharset(HttpRequest request) => TryCharset(request, out _);

    public static async Task CheckAsync(HttpRequest request, JsonTypeInfo body)
    {
        var sent = new MemoryStream();
        await request.Body.CopyToAsync(sent, request.HttpContext.RequestAborted);
        sent.Position = 0;
        request.Body = sent;
        TryCharset(request, out var charset);
        var utf8 = RequestBody.Utf8Text(InUtf8(sent.ToArray(), charset)) ?? throw new JsonException(NotValidText);
        using var document = JsonDocument.Parse(utf8, Lenient);
        if (!JsonText.IsWellFormed(document.RootElement)) throw new JsonException(NotValidText);
        ContextJsonNumbers.RequireFinite(document.RootElement, body);
    }

    private static bool TryCharset(HttpRequest request, out Encoding? charset)
    {
        charset = null;
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) || !type.Charset.HasValue) return true;
        try
        {
            charset = Encoding.GetEncoding(
                type.Charset.Value, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static byte[] InUtf8(byte[] sent, Encoding? charset)
    {
        if (charset is null || charset.CodePage == Encoding.UTF8.CodePage) return sent;
        try
        {
            return Encoding.UTF8.GetBytes(charset.GetString(sent));
        }
        catch (DecoderFallbackException failure)
        {
            throw new JsonException(NotValidText, failure);
        }
    }
}
