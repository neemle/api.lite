using System.Text.Json;

namespace Neemle.ApiLite;

internal static class McpWebhookParams
{
    internal static void RefuseRepeated(JsonElement root, params string[] members)
    {
        if (McpJsonRpc.RepeatedParameter(root, members) is { } twice) throw McpEventRefusedException.Invalid(twice);
    }

    internal static JsonElement Delivery(JsonElement parameters)
    {
        if (!parameters.TryGetProperty("delivery", out var delivery) || delivery.ValueKind != JsonValueKind.Object)
            throw McpEventRefusedException.Invalid("delivery");
        return McpJsonRpc.Twice(delivery, "mode", "url", "secret") is { } twice
            ? throw McpEventRefusedException.Invalid(twice)
            : delivery;
    }

    internal static string Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw McpEventRefusedException.Invalid(name);

    // The protocol's rule and no other: what the address points at is the application's to check.
    internal static Uri Callback(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            ? url
            : throw McpEventRefusedException.Invalid("url");

    // The signer holds the one rule of a secret; its refusal carries no part of the value.
    internal static McpWebhookSigner Signer(string secret)
    {
        try
        {
            return new McpWebhookSigner(secret);
        }
        catch (ArgumentException)
        {
            throw McpEventRefusedException.Invalid("secret");
        }
    }
}
