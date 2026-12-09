namespace Neemle.ApiLite;

internal static class McpWebhookIds
{
    internal const string Prefix = "msg_";
    internal const int IdBytes = 16;

    internal static string NewWebhookId(McpRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Span<byte> bytes = stackalloc byte[IdBytes];
        source.Fill(bytes);
        return Prefix + Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
