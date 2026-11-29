using System.Text.Encodings.Web;
using System.Text.Json;

namespace Neemle.ApiLite;

// Text for the prose channel of an MCP result.
public static class McpProse
{
    // A token quoted as a JSON string literal with relaxed escaping: the quotation mark, the backslash and control
    // characters are escaped, and other text, non-ASCII letters and HTML-significant characters included, stays as
    // written, so a reader sees the token as it was sent and can tell where it begins and ends.
    public static string Quoted(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return "\"" + JsonEncodedText.Encode(token, JavaScriptEncoder.UnsafeRelaxedJsonEscaping) + "\"";
    }
}
