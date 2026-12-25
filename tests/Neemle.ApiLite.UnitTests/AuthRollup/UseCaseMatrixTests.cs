using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UseCaseMatrixTests
{
    private const string Project = "tests/Neemle.ApiLite.UnitTests";

    private static readonly Regex Declared = new(
        @"^[ \t]*(?:public|internal)\s+(?:(?:sealed|static|abstract|partial)\s+)*class\s+(\w+)",
        RegexOptions.Multiline, TimeSpan.FromSeconds(10));

    private static readonly Regex Prefixed = new(@"\A\[SEC\]\[UC-0\d\d\]", RegexOptions.None, TimeSpan.FromSeconds(10));

    [Fact(DisplayName = "[APIL-160 AC1] every security-tagged test of the APIL-73 test folders starts with its use case")]
    public void Every_security_test_names_its_use_case()
    {
        var unprefixed = SecurityNames().Where(name => !Prefixed.IsMatch(name)).ToArray();

        Assert.Equal(Array.Empty<string>(), unprefixed);
    }

    [Theory(DisplayName = "[APIL-160 AC1] each use case of APIL-73 has a security-tagged test")]
    [InlineData("UC-029")]
    [InlineData("UC-030")]
    [InlineData("UC-031")]
    [InlineData("UC-032")]
    [InlineData("UC-033")]
    [InlineData("UC-034")]
    public void Each_use_case_has_a_security_test(string useCase) =>
        Assert.Contains(SecurityNames(), name => name.StartsWith($"[SEC][{useCase}]", StringComparison.Ordinal));

    private static string[] SecurityNames()
    {
        var types = typeof(UseCaseMatrixTests).Assembly.GetTypes().ToLookup(type => type.Name, StringComparer.Ordinal);
        return
        [
            .. Directory.EnumerateDirectories(Path.Combine(LibraryTree.Root, Project))
                .Where(folder => Covered(Path.GetFileName(folder)))
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                .SelectMany(file => Declared.Matches(File.ReadAllText(file)).Select(match => match.Groups[1].Value))
                .Distinct(StringComparer.Ordinal)
                .SelectMany(name => types[name])
                .SelectMany(type => type.GetMethods())
                .SelectMany(method => method.GetCustomAttributes<FactAttribute>())
                .Select(fact => fact.DisplayName ?? "")
                .Where(name => name.Contains("[SEC]", StringComparison.Ordinal)),
        ];
    }

    private static bool Covered(string folder) =>
        folder.StartsWith("Auth", StringComparison.Ordinal) || folder is "OpenApiValidity" or "CurrentUserIdentifier";
}
