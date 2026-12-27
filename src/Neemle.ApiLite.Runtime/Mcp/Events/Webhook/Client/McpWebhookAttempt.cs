namespace Neemle.ApiLite;

internal static class McpWebhookAttempt
{
    // The client may be the application's: one that throws counts as a refused connection, unless the caller gave up.
    internal static async Task<McpWebhookResponse> SendAsync(
        IMcpWebhookClient client, McpWebhookRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return await client.SendAsync(request, cancellationToken);
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return McpWebhookResponse.Refused;
        }
    }
}
