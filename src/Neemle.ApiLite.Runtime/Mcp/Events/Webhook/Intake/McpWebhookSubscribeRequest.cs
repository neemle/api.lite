using System.Text.Json;

namespace Neemle.ApiLite;

// The params of events/subscribe. It is a class and not a record so that no generated text holds the secret.
internal sealed class McpWebhookSubscribeRequest(
    McpEventsPollRequest read, string url, string secret, bool noExpiry, long? ttlMs)
{
    internal McpEventsPollRequest Read { get; } = read;

    internal string Url { get; } = url;

    internal string Secret { get; } = secret;

    // ttlMs was sent as null.
    internal bool NoExpiry { get; } = noExpiry;

    internal long? TtlMs { get; } = ttlMs;

    internal static McpWebhookSubscribeRequest Parse(JsonElement root)
    {
        McpWebhookParams.RefuseRepeated(root, "delivery", "ttlMs");
        var read = McpEventsPollRequest.Parse(root, paged: false);
        var parameters = root.GetProperty("params");
        var delivery = McpWebhookParams.Delivery(parameters);
        if (McpWebhookParams.Text(delivery, "mode") != "webhook") throw McpEventRefusedException.Invalid("mode");
        var url = McpWebhookParams.Text(delivery, "url");
        var secret = McpWebhookParams.Text(delivery, "secret");
        if (!parameters.TryGetProperty("ttlMs", out var ttl)) return new(read, url, secret, false, null);
        if (ttl.ValueKind == JsonValueKind.Null) return new(read, url, secret, true, null);
        return ttl.ValueKind == JsonValueKind.Number && ttl.TryGetInt64(out var asked) && asked > 0
            ? new McpWebhookSubscribeRequest(read, url, secret, false, asked)
            : throw McpEventRefusedException.Invalid("ttlMs");
    }
}
