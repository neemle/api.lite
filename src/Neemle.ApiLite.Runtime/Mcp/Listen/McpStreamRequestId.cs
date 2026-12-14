namespace Neemle.ApiLite;

internal static class McpStreamRequestId
{
    internal const int MaxLength = 256;

    internal static bool Allows(string raw) =>
        raw.Length <= MaxLength && (raw[0] is '"' or '-' || char.IsAsciiDigit(raw[0]));
}
