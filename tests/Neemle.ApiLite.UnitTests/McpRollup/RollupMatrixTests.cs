using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

// The roll-up of APIL-74 (APIL-169): the use cases of the tree against its tests, and its tests against the clock.
// Both are read from the test sources of the two test projects.
[Trait("Layer", "Unit")]
public sealed class RollupMatrixTests
{
    // The test folders of the leaves of the tree. UC-046 is carried by another tree.
    private static readonly string[] TreeFolders =
    [
        "McpCancellation", "McpDiscovery", "McpDistribution", "McpDocs", "McpEra", "McpEraToolsCall",
        "McpEraValidation", "McpEventAttribute", "McpEventDiagnostics", "McpEventSource", "McpEventsCore",
        "McpEventsListChanged", "McpEventsPoll", "McpEventsPush", "McpHarness", "McpListChanged", "McpListen",
        "McpProgress", "McpRegistry", "McpRegistryGate", "McpRegistryHost", "McpSignal", "McpSse", "McpToolAccess",
        "McpVisibility", "McpVisibilityRuntime", "McpWebhookBounds", "McpWebhookClient", "McpWebhookDelivery",
        "McpWebhookIds", "McpWebhookIntake", "McpWebhookSigner", "McpWirePins",
    ];

    private static readonly string[] Projects = ["Neemle.ApiLite.UnitTests", "Neemle.ApiLite.IntegrationTests"];

    // The lines that wait on the clock as an assertion window: APIL-100's, open as a finding on APIL-169.
    private static readonly string[] KnownWindows =
    [
        "Neemle.ApiLite.UnitTests/McpDistribution/SubscribeAttemptTests.cs: "
        + "Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(Observed)));",
        "Neemle.ApiLite.UnitTests/McpDistribution/SubscribeAttemptTests.cs: "
        + "await Task.WhenAny(second, Task.Delay(Observed));",
    ];

    // A string literal of one line.
    private static readonly Regex Literal = new(@"""((?:[^""\\]|\\.)*)""");

    // A display name is a literal, or literals joined with +.
    private static readonly Regex Named = new(@"DisplayName\s*=\s*((?:""(?:[^""\\]|\\.)*""\s*(?:\+\s*)?)+)");

    private static readonly Regex UseCase = new(@"\[UC-0\d\d\]");

    private static readonly Regex Clock = new(
        "Task[.]Delay|Thread[.]Sleep|Stopwatch|ElapsedMilliseconds|DateTime(Offset)?[.](Utc)?Now|Environment[.]TickCount");

    // A hold that ends when it is cancelled, and a poll under a failure detector, wait for no length of time.
    private static readonly Regex NoWindow = new(
        "Task[.]Delay[(](Timeout[.]Infinite(TimeSpan)?,|1, detector[.]Token[)])");

    [Theory(DisplayName = "[APIL-169 AC1] every use case of the tree has a security test")]
    [InlineData("040")]
    [InlineData("041")]
    [InlineData("042")]
    [InlineData("043")]
    [InlineData("044")]
    [InlineData("045")]
    [InlineData("047")]
    public void A_use_case_has_a_security_test(string useCase) =>
        Assert.Contains(SecurityTests(), name => name.Contains("[UC-" + useCase + "]", StringComparison.Ordinal));

    [Fact(DisplayName = "[APIL-169 AC1] every security test of the tree names its use case")]
    public void A_security_test_names_its_use_case()
    {
        Assert.All(TreeFolders, folder => Assert.NotEmpty(Sources(folder)));
        Assert.Empty(SecurityTests().Where(name => !UseCase.IsMatch(name)));
    }

    [Fact(DisplayName = "[APIL-169 AC1] a name written in parts is read whole")]
    public void A_name_in_parts_is_read_whole() =>
        Assert.Equal(
            ["a use case [UC-041]"],
            Names("[Fact(DisplayName = \"a use case \"\n    + \"[UC-041]\")]"));

    [Fact(DisplayName = "[APIL-169 AC10] no test of the tree waits a length of time, but the two recorded ones")]
    public void No_test_waits_on_the_clock()
    {
        var tests = System.IO.Path.Combine(LibraryTree.Root, "tests");
        var found = TreeFolders.SelectMany(Sources)
            .Concat(Directory.EnumerateFiles(
                System.IO.Path.Combine(tests, "Neemle.ApiLite.TestSupport", "Mcp"), "*.cs", SearchOption.AllDirectories))
            .SelectMany(file => File.ReadLines(file)
                .Where(line => Clock.IsMatch(NoWindow.Replace(Literal.Replace(line, "\"\""), "")))
                .Select(line => System.IO.Path.GetRelativePath(tests, file).Replace('\\', '/') + ": " + line.Trim()))
            .Order(StringComparer.Ordinal);

        Assert.Equal(KnownWindows, found);
    }

    private static IEnumerable<string> Sources(string folder) => Projects
        .Select(project => System.IO.Path.Combine(LibraryTree.Root, "tests", project, folder))
        .Where(Directory.Exists)
        .SelectMany(path => Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories));

    private static IEnumerable<string> Names(string source) => Named.Matches(source)
        .Select(match => string.Concat(Literal.Matches(match.Groups[1].Value).Select(part => part.Groups[1].Value)));

    private static IEnumerable<string> SecurityTests() => TreeFolders.SelectMany(Sources)
        .SelectMany(file => Names(File.ReadAllText(file)))
        .Where(name => name.Contains("[SEC]", StringComparison.Ordinal));
}
