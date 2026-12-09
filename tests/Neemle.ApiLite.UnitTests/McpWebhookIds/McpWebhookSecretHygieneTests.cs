using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookSecretHygieneTests
{
    private const string Sentinel = "SENTINEL-4f9c1d7a2b-secret-text";

    private static readonly string Material = Convert.ToBase64String(Encoding.ASCII.GetBytes(Sentinel));
    private static readonly string Secret = "whsec_" + Material;

    private static bool CarriesSecret(string text) =>
        Windows(Sentinel).Concat(Windows(Material)).Any(w => text.Contains(w, StringComparison.Ordinal));

    private static IEnumerable<string> Windows(string text) =>
        Enumerable.Range(0, text.Length - 7).Select(at => text.Substring(at, 8));

    private static string[] Thrown(Action act)
    {
        var thrown = Assert.ThrowsAny<Exception>(act);
        return [thrown.Message, thrown.ToString(), .. thrown.Data.Values.Cast<object>().Select(v => v.ToString()!)];
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC5 the sentinel secret is a valid secret, and nothing the signer "
        + "returns or prints carries it")]
    public void The_signer_outputs_carry_no_secret()
    {
        var signer = new McpWebhookSigner(Secret);

        var headers = signer.Sign(WebhookVectors.Id, WebhookVectors.Timestamp, WebhookVectors.Ascii("{}"), "sub_1");

        var texts = headers.SelectMany(h => new[] { h.Key, h.Value }).Append(signer.ToString()).ToArray();
        Assert.All(texts, t => Assert.False(CarriesSecret(t), t));
        Assert.True(CarriesSecret(Secret));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC5 no exception raised over a secret built from the sentinel carries "
        + "any part of it")]
    public void Refusals_over_the_sentinel_carry_no_secret()
    {
        var short23 = "whsec_" + Convert.ToBase64String(Encoding.ASCII.GetBytes(Sentinel[..23]));
        var cases = new Action[]
        {
            () => new McpWebhookSigner(Sentinel),
            () => new McpWebhookSigner(Secret.Insert(10, " ")),
            () => new McpWebhookSigner(short23),
            () => new McpWebhookSigner(Secret + "!"),
            () => new McpWebhookSigner(Secret.Replace('+', '-').Replace("=", string.Empty) + "~"),
        };

        var texts = cases.SelectMany(Thrown).ToArray();

        Assert.NotEmpty(texts);
        Assert.All(texts, t => Assert.False(CarriesSecret(t), t));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC5 no exception of the helpers and the id generator carries the "
        + "secret of a live signer")]
    public void Helper_refusals_carry_no_secret()
    {
        var signer = new McpWebhookSigner(Secret);
        var time = new ManualTimeProvider(DateTimeOffset.FromUnixTimeSeconds(1));
        var cases = new Action[]
        {
            () => McpWebhookVerifier.Verify(signer, null!, 1, [], "v1,x", time),
            () => McpWebhookVerifier.Verify(null!, "id", 1, [], "v1,x", time),
            () => McpWebhookVerifier.Verify(signer, "id", 1, [], "v1,x", null!),
            () => McpWebhookVerifier.WithinTolerance(1, null!),
            () => McpWebhookIds.NewWebhookId(null!),
            () => signer.Sign(null!, 1, [], "sub"),
            () => signer.Sign("id", 1, [], null!),
        };

        var texts = cases.SelectMany(Thrown).ToArray();

        Assert.Equal(cases.Length * 2, texts.Length);
        Assert.All(texts, t => Assert.False(CarriesSecret(t), t));
    }
}
