using Microsoft.AspNetCore.Http;
using Neemle.JsonLite;

namespace Neemle.ApiLite;

// A JSON answer: the value written by the json.lite codec registered for T, with the content type Results.Json answers
// with, and the status given (none given leaves the response's status as it is, as Results.Json does). The generated
// endpoints answer an Outcome<T> value with it; an action returning IResult may return one itself, and the T of every
// JsonLiteResult<T> written in the assembly is a codec root.
public sealed class JsonLiteResult<T> : IResult, IValueHttpResult, IValueHttpResult<T>, IContentTypeHttpResult, IStatusCodeHttpResult
{
    public JsonLiteResult(T value) => Value = value;

    public JsonLiteResult(T value, int statusCode)
    {
        Value = value;
        StatusCode = statusCode;
    }

    public T Value { get; }

    object? IValueHttpResult.Value => Value;

    public string ContentType => JsonLiteHttp.ContentType;

    public int? StatusCode { get; }

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var bytes = JsonCodec<T>.SerializeToUtf8Bytes(Value);
        if (StatusCode is { } status) httpContext.Response.StatusCode = status;
        httpContext.Response.ContentType = ContentType;
        return httpContext.Response.Body.WriteAsync(bytes, 0, bytes.Length);
    }
}
