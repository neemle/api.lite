using System.Text;

namespace Neemle.ApiLite;

internal static class McpWellFormedText
{
    private static readonly UTF8Encoding Strict = new(false, true);

    internal static byte[]? Utf8(string text)
    {
        try
        {
            return Strict.GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }
}
