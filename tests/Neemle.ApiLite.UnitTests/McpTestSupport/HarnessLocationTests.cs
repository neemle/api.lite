using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class HarnessLocationTests
{
    private const string Harness = "tests/Neemle.ApiLite.TestSupport/Mcp/";
    private const string OpenDuplicateDirectory = "tests/Shared/AuthFixtures/";
    private const string ExistingKestrelTest = "tests/Neemle.ApiLite.UnitTests/AdmissionPipelineTests.cs";

    [Fact(DisplayName = "[APIL-172] the one ManualTimeProvider of the tests is the harness's")]
    public void There_is_one_manual_time_provider()
    {
        var declaring = Declaring(@"\bclass\s+ManualTimeProvider\b");

        Assert.Equal(new[] { Harness + "ManualTimeProvider.cs" }, declaring);
    }

    [Fact(DisplayName = "[APIL-172] the one Kestrel host builder of the tests added since is the harness's")]
    public void There_is_one_new_kestrel_host_builder()
    {
        var building = Declaring(@"WebApplication\s*\.\s*CreateBuilder\b|\bUseKestrel\s*\(");

        Assert.Equal(new[] { Harness + "LoopbackMcpHost.cs", ExistingKestrelTest }, building);
    }

    private static string[] Declaring(string pattern)
    {
        var tests = Path.Combine(LibraryTree.Root, "tests");
        var regex = new Regex(pattern, RegexOptions.None, TimeSpan.FromSeconds(10));
        return
        [
            .. Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(LibraryTree.Root, file).Replace('\\', '/'))
                .Where(file => !file.Contains("/bin/", StringComparison.Ordinal))
                .Where(file => !file.Contains("/obj/", StringComparison.Ordinal))
                .Where(file => !file.StartsWith(OpenDuplicateDirectory, StringComparison.Ordinal))
                .Where(file => regex.IsMatch(File.ReadAllText(Path.Combine(LibraryTree.Root, file))))
                .Order(StringComparer.Ordinal),
        ];
    }
}
