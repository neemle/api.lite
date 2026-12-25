using System.Text;
using System.Text.Json;

namespace Neemle.ApiLite;

// The endpoint verification of the Events extension: a signed POST of a fresh challenge that the endpoint echoes.
internal static class McpWebhookHandshake
{
    internal const int ResponseLimit = 4096;
    internal const int ChallengeBytes = 16;
    internal const string ChallengeFailed = "challenge_failed";
    internal const string ConnectionRefused = "connection_refused";
    internal const string TimedOut = "timeout";
    internal const string TlsFailed = "tls_error";

    // Null: the endpoint is verified. Otherwise the reason it is not.
    internal static async Task<string?> VerifyAsync(
        IMcpWebhookClient client, McpWebhookSigner signer, McpRandomSource random, TimeProvider time,
        Uri url, string subscriptionId, CancellationToken cancellationToken)
    {
        var challenge = Challenge(random);
        var body = Encoding.UTF8.GetBytes("{\"type\":\"verification\",\"challenge\":\"" + challenge + "\"}");
        var headers = signer.Sign(
            McpWebhookIds.NewWebhookId(random), time.GetUtcNow().ToUnixTimeSeconds(), body, subscriptionId);
        var answer = await McpWebhookAttempt.SendAsync(
            client, new McpWebhookRequest(url, headers, body, ResponseLimit), cancellationToken);
        return answer.Outcome switch
        {
            McpWebhookOutcome.Answered => answer.Status is >= 200 and <= 299 || Echoes(answer, challenge)
                ? null
                : ChallengeFailed,
            McpWebhookOutcome.Timeout => TimedOut,
            McpWebhookOutcome.TlsError => TlsFailed,
            _ => ConnectionRefused,
        };
    }

    private static string Challenge(McpRandomSource random)
    {
        Span<byte> bytes = stackalloc byte[ChallengeBytes];
        random.Fill(bytes);
        return McpBase64Url.Encode(bytes);
    }

    private static bool Echoes(McpWebhookResponse answer, string challenge)
    {
        if (answer.Status is < 200 or > 299 || answer.Body.Length > ResponseLimit) return false;
        try
        {
            using var document = JsonDocument.Parse(answer.Body);
            var echoed = document.RootElement.GetProperty("challenge").GetString();
            return McpWebhookVerifier.SignatureMatches(challenge, echoed);
        }
        catch (JsonException)
        {
            return false;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
