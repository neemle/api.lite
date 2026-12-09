using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class McpWebhookTreeTextTests
{
    private const string KeyRoundTrip = "text.SequenceEqual(Convert.ToBase64String(decoded))";

    private static readonly string[] ComparisonTokens =
        ["==", "!=", "SequenceEqual", ".Equals(", "string.Equals", "CompareOrdinal", "string.Compare("];

    private static readonly string[] LoggingTokens =
        ["ILogger", "Console.", "Debug.", "Trace.", "EventSource", "Activity", "LoggerMessage"];

    private static string Tree()
    {
        var signer = LibraryTree.Path(
            "src", "Neemle.ApiLite.Runtime", "Mcp", "Events", "Webhook", "Signing", "McpWebhookSigner.cs");
        return Path.GetDirectoryName(signer)!;
    }

    private static IEnumerable<(string File, int Line, string Text)> Lines() =>
        Directory.EnumerateFiles(Tree(), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .SelectMany(f => File.ReadAllLines(f).Select((text, i) => (Path.GetFileName(f), i + 1, text)));

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 no line of the claim tree compares signature bytes with == or "
        + "SequenceEqual; the one SequenceEqual is the key round trip of the signer")]
    public void No_comparison_of_signature_bytes_outside_the_fixed_time_helper()
    {
        var hits = Lines()
            .Where(l => ComparisonTokens.Any(t => l.Text.Contains(t, StringComparison.Ordinal)))
            .Where(l => !l.Text.Contains(KeyRoundTrip, StringComparison.Ordinal))
            .Select(l => $"{l.File}:{l.Line}: {l.Text.Trim()}")
            .ToArray();

        Assert.Empty(hits);
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC3 the verification helper compares with FixedTimeEquals, once")]
    public void The_helper_uses_the_fixed_time_comparison()
    {
        var helper = File.ReadAllText(Path.Combine(Tree(), "McpWebhookVerifier.cs"));

        Assert.Single(Regex.Matches(helper, @"CryptographicOperations\.FixedTimeEquals\("));
    }

    [Fact(DisplayName = "[SEC][UC-045] APIL-176 AC5 the claim tree writes no log text, so the thrown strings are the "
        + "only text it produces")]
    public void The_tree_writes_no_log_text()
    {
        var hits = Lines()
            .Where(l => LoggingTokens.Any(t => l.Text.Contains(t, StringComparison.Ordinal)))
            .Select(l => $"{l.File}:{l.Line}: {l.Text.Trim()}")
            .ToArray();

        Assert.Empty(hits);
    }
}
