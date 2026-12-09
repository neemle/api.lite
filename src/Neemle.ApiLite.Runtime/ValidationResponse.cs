using System.Globalization;
using System.Text;

namespace Neemle.ApiLite;

public static class ValidationResponse
{
    public static string ErrorBody(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var body = new StringBuilder(message.Length + 12).Append("{\"error\":\"");
        for (var i = 0; i < message.Length; i++)
        {
            var c = message[i];
            if (c == '"') body.Append("\\\"");
            else if (c == '\\') body.Append("\\\\");
            else if (c < ' ') body.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
            else if (char.IsHighSurrogate(c) && i + 1 < message.Length && char.IsLowSurrogate(message[i + 1]))
            {
                body.Append(c).Append(message[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c)) body.Append('\uFFFD');
            else body.Append(c);
        }

        return body.Append("\"}").ToString();
    }
}
