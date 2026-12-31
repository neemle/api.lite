using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// JSON at the HTTP boundary, through the json.lite codec this assembly's generator registered for T. The generated
// endpoint reads its body with ReadBodyAsync, and ReadBody reads the same from bytes. The other members are for JSON
// the application exchanges over HTTP outside a generated endpoint (a token or header carrying a JSON document, the
// body of an outbound request or of a response it reads back), so that it holds the typed value and never the text.
// T must be a codec root (see docs/json.md).
public static class JsonLiteHttp
{
    public const string ContentType = "application/json; charset=utf-8";

    // Reads the whole body and decodes it as one JSON value, in the charset the content type declares (UTF-8 when it
    // declares none). A UTF-8 byte order mark is skipped, as a streamed System.Text.Json read skips it. Malformed input,
    // a charset that is not known, text that is not valid in the charset, a member sent twice, a wrong token, a number an
    // enum does not define, an empty body, and unreadable text or a number beyond double range anywhere in it all throw
    // JsonException.
    public static async Task<T> ReadBodyAsync<T>(HttpRequest request)
    {
        var bytes = await RequestBody.ReadDeclaredAsync(request, request.HttpContext.RequestAborted)
            ?? throw new JsonException(NotUtf8);
        return Decode<T>(bytes);
    }

    // The same for a request body that is already bytes: UTF-8, as a body whose content type declares no charset is
    // read, and held to what ReadBodyAsync holds a request to. An empty array throws like an empty body.
    public static T ReadBody<T>(byte[] utf8)
    {
        ArgumentNullException.ThrowIfNull(utf8);
        return Decode<T>(RequestBody.Utf8Text(utf8) ?? throw new JsonException(NotUtf8));
    }

    private const string NotUtf8 = "The request body is not valid UTF-8.";

    private static T Decode<T>(byte[] bytes)
    {
        var value = JsonLiteAdapters.AsRequest(() => JsonCodec<T>.Deserialize(bytes));
        return JsonText.Fault(bytes) is { } fault ? throw new JsonException(fault) : value;
    }

    // The JSON text of a value.
    public static string ToJson<T>(T value) => JsonCodec<T>.Serialize(value);

    // The UTF-8 bytes of the JSON text of a value.
    public static byte[] ToUtf8Json<T>(T value) => JsonCodec<T>.SerializeToUtf8Bytes(value);

    // Decodes a JSON text. Malformed input and a wrong token throw JsonException.
    public static T FromJson<T>(string json) => JsonCodec<T>.Deserialize(json);

    // Decodes a JSON text received from elsewhere: false, with the default value, when the text is null, empty or
    // whitespace, is malformed or does not hold a T. A JSON null is decoded (true) as the default value.
    public static bool TryFromJson<T>(string? json, out T? value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(json)) return false;
        try
        {
            value = JsonCodec<T>.Deserialize(json);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
