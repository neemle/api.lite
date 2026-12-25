using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed partial class EventTreeGrepTests
{
    private static string Mcp => Path.Combine(
        Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!,
        "Mcp");

    private static IEnumerable<string> Owned() =>
        new[] { "Events/Registry", "Events/List" }
            .SelectMany(folder => Directory.GetFiles(Path.Combine(Mcp, folder), "*.cs"));

    [GeneratedRegex(@"StringComparer|StringComparison|[.]Equals\(|string[.]Compare|CompareOrdinal|CompareTo\(")]
    private static partial Regex OtherComparison();

    [GeneratedRegex(@"[Nn]ame\s*[!=]=|[!=]=\s*[\w.!]*[Nn]ame\b")]
    private static partial Regex NameEquality();

    [GeneratedRegex(@"new Dictionary<|ToFrozenDictionary\(|new HashSet<|ToHashSet\(|OrderBy|GroupBy|Distinct\(")]
    private static partial Regex Keyed();

    [GeneratedRegex(@"TimeProvider|DateTime|Stopwatch|Task[.]Delay|TickCount|Thread[.]Sleep|GetTimestamp")]
    private static partial Regex Clock();

    private const string Comparer = "McpEventNames.Comparer";

    internal static IEnumerable<string> Violations(string text) =>
        text.Split('\n').Where(line => OtherComparison().IsMatch(line) || NameEquality().IsMatch(line)
            || (Keyed().IsMatch(line) && !line.Contains(Comparer, StringComparison.Ordinal)));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] outside McpEventNames.cs no file of the event trees names "
                        + "another comparer, compares a name for equality, or builds a keyed collection without the "
                        + "one comparer")]
    public void One_comparer_is_the_only_name_comparison()
    {
        var files = Owned().Where(file => Path.GetFileName(file) != "McpEventNames.cs").ToArray();

        Assert.NotEmpty(files);
        Assert.All(files, file => Assert.Empty(Violations(File.ReadAllText(file))));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-108 AC8] the scan finds each comparison it is written to find")]
    [InlineData("a.Name.Equals(b.Name, StringComparison.Ordinal)")]
    [InlineData("if (type.Name == other) return;")]
    [InlineData("if (other != name) return;")]
    [InlineData("var set = new HashSet<string>();")]
    [InlineData("var map = new Dictionary<string, int>(StringComparer.Ordinal);")]
    [InlineData("types.OrderBy(x => x.Name);")]
    [InlineData("string.Compare(a, b)")]
    public void The_scan_finds_a_planted_comparison(string line) => Assert.Single(Violations(line));

    [Fact(DisplayName = "[SEC][UC-045] [APIL-108 AC8] the scan lets the one comparer through")]
    public void The_scan_passes_the_one_comparer() =>
        Assert.Empty(Violations("var map = new Dictionary<string, int>(McpEventNames.Comparer);"));

    [Fact(DisplayName = "[UC-045] [APIL-108 AC9] the event trees and the discover handler read no clock: no "
                        + "TimeProvider, DateTime, Stopwatch, delay or sleep")]
    public void The_leaf_reads_no_clock()
    {
        var files = Owned().Append(Path.Combine(Mcp, "Discovery", "McpServerDiscover.cs")).ToArray();

        Assert.True(files.Length > 10);
        Assert.All(files, file => Assert.DoesNotMatch(Clock(), File.ReadAllText(file)));
    }

    [Theory(DisplayName = "[UC-045] [APIL-108 AC9] the clock scan finds each use it is written to find")]
    [InlineData("TimeProvider time;")]
    [InlineData("var now = DateTime.UtcNow;")]
    [InlineData("var watch = Stopwatch.StartNew();")]
    [InlineData("await Task.Delay(1);")]
    [InlineData("Thread.Sleep(1);")]
    public void The_clock_scan_finds_a_planted_use(string line) => Assert.Matches(Clock(), line);
}
