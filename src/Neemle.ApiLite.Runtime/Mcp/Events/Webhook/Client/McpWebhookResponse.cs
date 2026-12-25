namespace Neemle.ApiLite;

/// <summary>What one attempt got back.</summary>
/// <param name="Outcome">How the attempt ended.</param>
/// <param name="Status">The HTTP status when the endpoint answered; otherwise 0.</param>
/// <param name="Body">The body of a 2xx answer as far as the request asked for it; empty for any other status.</param>
public sealed record McpWebhookResponse(
    McpWebhookOutcome Outcome, int Status = 0, ReadOnlyMemory<byte> Body = default)
{
    internal static McpWebhookResponse Refused { get; } = new(McpWebhookOutcome.ConnectionRefused);
}
