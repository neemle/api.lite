namespace Neemle.ApiLite;

/// <summary>What one attempt got back.</summary>
/// <param name="Outcome">How the attempt ended.</param>
/// <param name="Status">The HTTP status when the endpoint answered; otherwise 0.</param>
/// <param name="Body">The answer's body as far as the request asked for it.</param>
public sealed record McpWebhookResponse(
    McpWebhookOutcome Outcome, int Status = 0, ReadOnlyMemory<byte> Body = default)
{
    internal static McpWebhookResponse Refused { get; } = new(McpWebhookOutcome.ConnectionRefused);
}
