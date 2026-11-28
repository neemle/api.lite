using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// The OK answer of a generated endpoint: the value written by the json.lite codec registered for T, with the content
// type Results.Json answers with.
public sealed class JsonLiteResult<T> : IResult, IValueHttpResult, IValueHttpResult<T>, IContentTypeHttpResult
{
    public JsonLiteResult(T value) => Value = value;

    public T Value { get; }

    object? IValueHttpResult.Value => Value;

    public string ContentType => JsonLiteHttp.ContentType;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var bytes = JsonCodec<T>.SerializeToUtf8Bytes(Value);
        httpContext.Response.ContentType = ContentType;
        return httpContext.Response.Body.WriteAsync(bytes, 0, bytes.Length);
    }
}
