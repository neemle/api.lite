using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The MCP pages against the code: the options, the diagnostics of the event declarations, the links and the sentences
// that state a limit (APIL-123).
[Trait("Layer", "Unit")]
public sealed class DocsMcpTests
{
    private static readonly string[] OptionPages = ["concepts.md", "mcp-events.md", "configuration-manual.md"];

    private static readonly string[] LinkPages =
        ["concepts.md", "mcp-events.md", "configuration-manual.md", "README.md"];

    private static string Page(string name) => File.ReadAllText(LibraryTree.Path("docs", name));

    private static string Prose(string name) => Regex.Replace(Page(name), @"\s+", " ");

    private static PropertyInfo[] Options() =>
        typeof(McpOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance);

    [Fact(DisplayName = "[APIL-123 AC2] every McpOptions member the pages mention exists")]
    public void Mentioned_options_exist()
    {
        var names = Options().Select(option => option.Name).ToHashSet(StringComparer.Ordinal);
        var mentioned = OptionPages
            .SelectMany(page => Regex.Matches(Page(page), @"McpOptions\.([A-Za-z]+)"))
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(mentioned);
        Assert.DoesNotContain(mentioned, name => !names.Contains(name));
    }

    [Fact(DisplayName = "[APIL-123 AC2] every default the configuration manual states is the option's default")]
    public void Stated_defaults_are_the_defaults()
    {
        var stated = Regex
            .Matches(Page("configuration-manual.md"), @"^\| `McpOptions\.([A-Za-z]+)` \| `([^`]*)` \|", RegexOptions.Multiline)
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value, StringComparer.Ordinal);
        var fresh = new McpOptions();

        Assert.Equal(
            Options().Select(option => option.Name + "=" + Shown(option.GetValue(fresh))).Order(StringComparer.Ordinal),
            stated.Select(row => row.Key + "=" + row.Value).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "[APIL-123 AC2] every public McpOptions member is named in a page")]
    public void Every_option_is_documented()
    {
        var pages = string.Concat(OptionPages.Select(Page));

        Assert.DoesNotContain(
            Options().Select(option => option.Name), name => !Regex.IsMatch(pages, @"\b" + name + @"\b"));
    }

    [Theory(DisplayName = "[APIL-123 AC2] the diagnostics of the event declarations are in the diagnostics page")]
    [InlineData("APILITE052")]
    [InlineData("APILITE053")]
    [InlineData("APILITE068")]
    public void The_event_diagnostics_are_listed(string id) =>
        Assert.Contains("| `" + id + "` |", Page("diagnostics.md"), StringComparison.Ordinal);

    [Fact(DisplayName = "[APIL-123 AC3] every relative link and anchor of the MCP pages resolves")]
    public void Links_resolve()
    {
        var broken = new List<string>();
        foreach (var page in LinkPages)
        {
            var file = LibraryTree.Path("docs", page);
            foreach (Match link in Regex.Matches(Unfenced(Page(page)), @"\]\(([^)\s]+)\)"))
            {
                var target = link.Groups[1].Value;
                if (target.Contains(':', StringComparison.Ordinal)) continue;
                var parts = target.Split('#', 2);
                var resolved = parts[0].Length == 0
                    ? file
                    : System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file)!, parts[0]));
                if (!File.Exists(resolved) && !Directory.Exists(resolved)) broken.Add(page + ": " + target);
                else if (parts.Length == 2 && !Anchors(File.ReadAllText(resolved)).Contains(parts[1]))
                    broken.Add(page + ": " + target);
            }
        }

        Assert.Empty(broken);
    }

    [Theory(DisplayName = "[APIL-123 AC4] [APIL-123 AC6] each stated limit and duty is in its page")]
    [InlineData("concepts.md", "The signal is not durable and is delivered at most once")]
    [InlineData("concepts.md", "The registry is per process")]
    [InlineData("concepts.md", "A forged `Host` header with an equal `Origin` passes")]
    [InlineData("concepts.md", "`X-Forwarded-*` is not read")]
    [InlineData("concepts.md", "one caller can hold every stream slot")]
    [InlineData("concepts.md", "`GET` and `DELETE` stay `405` with `Allow: POST`, unchanged")]
    [InlineData("concepts.md", "served byte for byte as before")]
    [InlineData("mcp-events.md", "extension is Beta")]
    [InlineData("mcp-events.md", "A revoked credential takes effect at the next request")]
    [InlineData("mcp-events.md", "The connect timeout is not verified")]
    [InlineData("mcp-events.md", "Callback address protection and load limits")]
    [InlineData("mcp-events.md", "any signed-in caller can make the server POST to any https URL, internal addresses "
                                 + "included")]
    [InlineData("mcp-events.md", "the error reason tells that caller whether it connected")]
    [InlineData("mcp-events.md", "Covering DNS rebinding needs a check at connect time")]
    [InlineData("mcp-events.md", "The protocol's duty to validate callback URLs rests on the application")]
    public void Limits_are_stated(string page, string phrase) =>
        Assert.Contains(phrase, Prose(page), StringComparison.Ordinal);

    private static string Shown(object? value) => value switch
    {
        bool flag => flag ? "true" : "false",
        TimeSpan span => ((long)span.TotalMilliseconds).ToString(CultureInfo.InvariantCulture) + " ms",
        ReadOnlyMemory<byte> key => key.IsEmpty ? "empty" : "set",
        IList<string> list => list.Count == 0 ? "empty" : "set",
        TimeProvider time => time == TimeProvider.System ? "TimeProvider.System" : "other",
        _ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
    };

    private static string Unfenced(string markdown) =>
        Regex.Replace(markdown, @"^```.*?^```", "", RegexOptions.Multiline | RegexOptions.Singleline);

    // The heading slugs: lower case, punctuation dropped, each space a hyphen.
    private static HashSet<string> Anchors(string markdown) =>
        Regex.Matches(Unfenced(markdown), @"^#{1,6} (.+?)\s*$", RegexOptions.Multiline)
            .Select(match => Regex.Replace(match.Groups[1].Value.ToLowerInvariant(), @"[^a-z0-9 _-]", ""))
            .Select(text => text.Replace(' ', '-'))
            .ToHashSet(StringComparer.Ordinal);
}
