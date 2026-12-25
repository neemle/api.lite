namespace Neemle.ApiLite;

/// <summary>
/// The only way the library contacts a webhook callback URL. An application replaces or wraps it, for one, to check the
/// address before the request: the library does no address checking of its own.
/// </summary>
public interface IMcpWebhookClient
{
    /// <summary>
    /// One attempt. A redirect answer is not followed. An implementation that refuses a URL answers
    /// <see cref="McpWebhookOutcome.ConnectionRefused"/>; the library takes an exception as that answer too.
    /// </summary>
    Task<McpWebhookResponse> SendAsync(McpWebhookRequest request, CancellationToken cancellationToken = default);
}
