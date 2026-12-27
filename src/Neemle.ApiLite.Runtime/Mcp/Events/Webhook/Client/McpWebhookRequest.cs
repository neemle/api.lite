namespace Neemle.ApiLite;

/// <summary>One POST to a webhook endpoint. The body is JSON.</summary>
/// <param name="Url">The https callback URL.</param>
/// <param name="Headers">The request headers, the signing headers among them.</param>
/// <param name="Body">The exact bytes that were signed.</param>
/// <param name="ResponseLimit">
/// How much of a 2xx answer's body the caller reads; 0 reads none of it. A longer body is returned as its first
/// ResponseLimit + 1 bytes, so the caller can tell that it did not fit. No body of another status is read.
/// </param>
public sealed record McpWebhookRequest(
    Uri Url,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    ReadOnlyMemory<byte> Body,
    int ResponseLimit = 0);
