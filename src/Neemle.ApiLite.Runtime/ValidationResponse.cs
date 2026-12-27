using System.Globalization;
using System.Text;

#if APILITE_GENERATOR
namespace Neemle.ApiLite.Generator;

internal
#else
namespace Neemle.ApiLite;

public
#endif
static class ValidationResponse
{
    internal const string CurrentUserNotGuid = "the current user's identifier is not a GUID";

    public static string ErrorBody(string message)
    {
        System.ArgumentNullException.ThrowIfNull(message);
        return Text(new StringBuilder(message.Length + 12).Append("{\"error\":"), message).Append('}').ToString();
    }

#if !APILITE_GENERATOR
    // The list-mode answer (ApiLiteValidationErrors=list): "error" is the first message, as in first-error mode, then
    // every collected error, and "truncated" only when the sink dropped one. The sink holds at least one error.
    public static string ErrorsBody(ValidationErrorSink sink)
    {
        System.ArgumentNullException.ThrowIfNull(sink);
        var body = Text(new StringBuilder("{\"error\":"), sink.Errors[sink.Errors.Count - 1].Message).Append(",\"errors\":[");
        for (var i = 0; i < sink.Errors.Count; i++)
        {
            var error = sink.Errors[i];
            if (i > 0) body.Append(',');
            body.Append("{\"field\":\"").Append(error.Field).Append('"');
            body.Append(",\"code\":\"").Append(error.Code).Append('"');
            body.Append(",\"message\":\"").Append(error.Message).Append("\"}");
        }

        body.Append(']');
        if (sink.Truncated) body.Append(",\"truncated\":true");
        return body.Append('}').ToString();
    }
#endif

    // One JSON string: a quote, a backslash and a control character are escaped, a lone surrogate becomes U+FFFD.
    private static StringBuilder Text(StringBuilder body, string text)
    {
        body.Append('"');
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"') body.Append("\\\"");
            else if (c == '\\') body.Append("\\\\");
            else if (c < ' ') body.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                body.Append(c).Append(text[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c)) body.Append('\uFFFD');
            else body.Append(c);
        }

        return body.Append('"');
    }
}
